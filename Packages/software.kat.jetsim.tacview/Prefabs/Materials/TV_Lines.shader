// The lines out of an aircraft, like Tacview's: lift solid red, the nose dashed and the wings solid in the side's light
// colour. Each is a quad between its ends that turns towards the viewer. Its normal is the way it goes, uv how far along
// it and which side, and uv2 which line it is.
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
        [HideInInspector] _TableHalf ("Half the table's size, and whether to cut", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-2" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _LiftColor;
            float _Width;
            float _Dash;
            float4 _Shown;
            float _Size;
            float4x4 _WorldToTable;
            float4 _TableHalf;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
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
                float along : TEXCOORD0; // Table units.
                float3 table : TEXCOORD1;
                nointerpolation float line_ : TEXCOORD2;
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

                float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                float3 along = normalize(mul((float3x3)unity_ObjectToWorld, v.normal));
                float3 side = cross(along, normalize(world - _WorldSpaceCameraPos));
                side /= max(length(side), 1e-4);
                world += side * (v.uv.y * _Width * 0.5);
                o.pos = UnityWorldToClipPos(world);
                // A line that's off has no size.
                float shown = v.which.x < 0.5 ? _Shown.x : v.which.x < 1.5 ? _Shown.y : _Shown.z;
                if (shown < 0.5) o.pos = float4(0, 0, 0, 1);
                o.table = mul(_WorldToTable, float4(world, 1)).xyz;
                o.along = v.uv.x * _Size;
                o.line_ = v.which.x;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                if (_TableHalf.z > 0) clip(min(min(_TableHalf.x - abs(i.table.x), _TableHalf.y - abs(i.table.z)), i.table.y - _TableHalf.w));
                // The nose's is dashed, starting with a dash.
                if (i.line_ > 1.5) clip(0.5 - frac(i.along / _Dash));
                return i.line_ < 0.5 ? _LiftColor : UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            }
            ENDCG
        }
    }
}
