// The trail behind each aircraft, like Tacview's: the last part of its flight, as wide as its wings and banked with them,
// in its side's light colour on top and dark one underneath. The mesh has both edges of the trail at the aircraft's place,
// with a normal out to the wing tip. uv is the time and the bottom colour as one number, negative where the front of the
// mesh is the bottom. The colour is the top's, with which edge it is in alpha. It's drawn after the aircraft, and where it's
// inside its own, a little further back.
Shader "KatSoftware/JetSim/Tacview/Ribbon"
{
    Properties
    {
        _Alpha ("Alpha at the aircraft", Range(0, 1)) = 0.95
        _Edge ("Where the light edge underneath starts", Range(0, 1)) = 0.75
        _MinHalfWidth ("Least half width, in table units", Float) = 0.0006
        [HideInInspector] _WidthScale ("How much wider than real", Float) = 1
        [HideInInspector] _TableHalf ("Half the table's size, and whether to cut", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-3" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float _Alpha;
            float _Edge;
            float _MinHalfWidth;
            float _MapScale; // Table units per metre.
            float _WidthScale;
            float _Now;
            float _Length; // Seconds.
            float4x4 _WorldToTable;
            float4 _TableHalf;
            static const float _NEAR = 0.3; // Seconds behind the aircraft that are all the way back,
            static const float _FAR = 0.8; // and that aren't any more.
            static const float _BACK = 1.3; // Half widths.

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR; // The top's, and the edge.
                float time : TEXCOORD0;
                float3 table : TEXCOORD1;
                UNITY_FOG_COORDS(2)
                nointerpolation float4 bottom : TEXCOORD3; // And whether the front is the top.
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                v.normal *= _WidthScale;
                float halfWidth = length(v.normal);
                float widened = max(halfWidth, _MinHalfWidth / max(_MapScale, 1e-9));
                float3 local = v.vertex.xyz + v.normal * (widened / max(halfWidth, 1e-6));
                float4 world = mul(unity_ObjectToWorld, float4(local, 1));
                o.pos = UnityWorldToClipPos(world.xyz);
                o.table = mul(_WorldToTable, world).xyz;
                o.time = v.uv.x;
                // So its own aircraft isn't covered by it. Only there, or trails near the ground would be under it.
                float back = _BACK * saturate((_FAR - (_Now - v.uv.x)) / (_FAR - _NEAR)) * length(mul((float3x3)unity_ObjectToWorld, v.normal));
                float4 further = UnityWorldToClipPos(world.xyz + normalize(world.xyz - _WorldSpaceCameraPos) * back);
                o.pos.z = further.z / further.w * o.pos.w;
                float code = abs(v.uv.y);
                float3 bottom = float3(floor(code / 65536), fmod(floor(code / 256), 256), fmod(code, 256)) / 255;
                float3 top = v.color.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                bottom = GammaToLinearSpace(bottom);
                top = GammaToLinearSpace(top);
                #endif
                o.bottom = float4(bottom, v.uv.y >= 0 ? 1 : -1);
                o.color = float4(top, v.color.a * 2 - 1);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                float age = _Now - i.time;
                clip(min(age, _Length - age));
                if (_TableHalf.z > 0) clip(min(min(_TableHalf.x - abs(i.table.x), _TableHalf.y - abs(i.table.z)), i.table.y - _TableHalf.w));
                // Underneath, the edges are the top's colour, as if it wrapped around.
                bool top = facing * i.bottom.w > 0;
                float edge = top ? 1 : smoothstep(_Edge, _Edge + 0.08, abs(i.color.a));
                fixed4 c = fixed4(lerp(i.bottom.rgb, i.color.rgb, edge), _Alpha * (1 - age / _Length));
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
