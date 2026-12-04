// The lines out of an aircraft, like Tacview's: lift solid red, the nose dashed and the wings solid in the side's light
// colour. Each is a quad between its ends that turns towards the viewer. Its normal is the way it goes, uv how far along
// it and which side, and uv2 which line it is. See TV_Pixels.cginc for the anti-aliasing, and TV_Placement.cginc for where
// the aircraft is.
Shader "KatSoftware/JetSim/Tacview/Lines"
{
    Properties
    {
        _Color ("Side's light colour", Color) = (1, 1, 1, 1)
        _LiftColor ("Lift vector", Color) = (1, 0, 0, 1)
        _Width ("Width, in metres", Float) = 0.0009
        _Dash ("Dash and gap, in metres", Float) = 0.012
        [HideInInspector] _Shown ("Which lines", Vector) = (1, 0, 1, 0)
        [HideInInspector] _Size ("Length of the lift line, in table units", Float) = 0.06
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it as, or -1", Float) = -1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-3" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask RGB

        CGINCLUDE
        #include "TV_Pixels.cginc"
        #include "TV_Placement.cginc"

        fixed4 _LiftColor;
        float _Width;
        float _Dash;
        float4 _Shown;
        float _Size;
        static const float _NEARER = 2; // Half widths.
        float4x4 _WorldToTable;
        float4 _TableView;
        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_DEFINE_INSTANCED_PROP(float, _TVVehicle)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct appdata
        {
            float4 vertex : POSITION;
            float3 normal : NORMAL;
            float2 uv : TEXCOORD0;
            float2 which : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            float3 table : TEXCOORD0;
            float3 along : TEXCOORD1; // From its start, to its end, and a pixel, all in the world.
            float2 side : TEXCOORD2; // From its middle, and a pixel.
            nointerpolation float2 line_ : TEXCOORD3; // Which, and dashes per unit.
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_TRANSFER_INSTANCE_ID(v, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            float placed;
            float4x4 objectToWorld = mul(TV_Placement(UNITY_ACCESS_INSTANCED_PROP(Props, _TVVehicle), placed), unity_ObjectToWorld);
            float3 world = mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz;
            float3 along = mul((float3x3)objectToWorld, v.normal);
            float unit = max(length(along), 1e-9); // What uv.x's 1 is in the world.
            along /= unit;
            float3 side = cross(along, normalize(world - _WorldSpaceCameraPos));
            float turned = length(side); // 0 seen from its end, where a pixel is a lot of it.
            side /= max(turned, 1e-4);
            float pixel = WorldPerPixel(max(UnityWorldToClipPos(world).w, 1e-4));
            float alongPixel = pixel / max(turned, 0.05);
            float total = (v.which.x < 0.5 ? 1 : v.which.x < 1.5 ? 1.5 : 2) * unit;
            float grown = v.uv.x > 0.01 ? _GROWN * alongPixel : -_GROWN * alongPixel;
            float across = v.uv.y * (DrawnHalf(_Width * 0.5 / pixel) + _GROWN) * pixel;
            world += side * across + along * grown;
            // Its depth is its middle's all across, a little nearer. Otherwise the ground hides the half of it that turning
            // towards the viewer puts under the ground.
            float3 middle = world - side * across;
            o.pos = UnityWorldToClipPos(world);
            float4 nearer = UnityWorldToClipPos(middle - normalize(middle - _WorldSpaceCameraPos) * (_NEARER * abs(across)));
            if (nearer.w > 1e-3) o.pos.z = nearer.z / nearer.w * o.pos.w;
            // A line that's off has no size.
            float shown = v.which.x < 0.5 ? _Shown.x : v.which.x < 1.5 ? _Shown.y : _Shown.z;
            if (shown < 0.5 || placed <= 0) o.pos = float4(0, 0, 0, 1);
            o.table = mul(_WorldToTable, float4(world, 1)).xyz;
            float at = v.uv.x * unit + grown;
            o.along = float3(at, total - at, alongPixel);
            o.side = float2(across, pixel);
            o.line_ = float2(v.which.x, _Size / (unit * _Dash));
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float alpha = Coverage(_Width * 0.5 / i.side.y, i.side.x / i.side.y);
            // The nose's is dashed, starting with a dash.
            if (i.line_.x > 1.5) alpha *= DashCoverage(i.along.x * i.line_.y, i.along.z * i.line_.y, (i.along.x + i.along.y) * i.line_.y);
            else alpha *= saturate(i.along.x / i.along.z + 0.5) * saturate(i.along.y / i.along.z + 0.5);
            alpha *= ViewShare(i.table.xyz, _TableView);
            clip(alpha - 0.002);
            fixed4 c = i.line_.x < 0.5 ? _LiftColor : UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            c.a *= alpha;
            return c;
        }

        fixed4 fragBehind(v2f i) : SV_Target
        {
            fixed4 c = frag(i);
            c.a *= _BEHIND;
            return c;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment frag
            #pragma multi_compile_instancing
            ENDCG
        }

        // Where the terrain is in front of it. See TV_Pixels.cginc.
        Pass
        {
            ZTest Greater
            ZWrite Off
            Stencil
            {
                Ref 64
                ReadMask 64
                Comp Equal
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment fragBehind
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
