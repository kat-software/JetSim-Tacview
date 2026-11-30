// A white line around an aircraft, like Tacview's: the back of the model, pushed out a little along its smooth normals. The
// model is drawn over it, so only what's outside shows. TV_OutlineBaker makes the meshes.
Shader "KatSoftware/JetSim/Tacview/Outline"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Pixels ("Width, in pixels of a 1440 pixel high picture", Float) = 1.5
        _Most ("Most of half the model's length", Range(0, 1)) = 0.12
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-3" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Front
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _Pixels;
            float _Most;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0; // Half the model's longest side.
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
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

                float4 pos = UnityObjectToClipPos(v.vertex);
                // The normals are for the model as it's shown, so they only need turning.
                float3x3 object = (float3x3)unity_ObjectToWorld;
                float3 x = float3(object._m00, object._m10, object._m20);
                float scale = length(x);
                float3 normal = v.normal.x * (x / scale) + v.normal.y * normalize(float3(object._m01, object._m11, object._m21))
                    + v.normal.z * normalize(float3(object._m02, object._m12, object._m22));

                // Which way that goes on the screen, in pixels.
                float4 along = mul(UNITY_MATRIX_VP, float4(normal, 0));
                float2 way = (along.xy * pos.w - pos.xy * along.w) * _ScreenParams.xy;
                way /= max(length(way), 1e-6);

                // As wide in any resolution, at least a pixel and a half, and never much of a small model.
                float pixels = max(_Pixels * _ScreenParams.y / 1440.0, min(_Pixels, 1.5));
                float halfLength = v.uv.x * scale * abs(UNITY_MATRIX_P._m11) / pos.w * _ScreenParams.y * 0.5;
                pixels = min(pixels, _Most * halfLength);
                pos.xy += way * (pixels * 2.0 / _ScreenParams.xy) * pos.w;
                o.pos = pos;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                return UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            }
            ENDCG
        }
    }
}
