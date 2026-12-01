// An aircraft or a weapon where the terrain is in front of it, in its side's colour, whatever the model's own shader is. It's
// the outline mesh's second part, the whole model with smooth normals. Each pixel is only drawn once, so it's as see-through
// everywhere. See TV_Pixels.cginc.
Shader "KatSoftware/JetSim/Tacview/Behind"
{
    Properties
    {
        _Side ("Color", Color) = (0.8, 0.8, 0.8, 1)
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        // After every model.
        Tags { "Queue" = "Transparent-4" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        ZTest Greater
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask RGB
        Stencil
        {
            Ref 64
            ReadMask 96
            WriteMask 32
            Comp Equal
            Pass Invert
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "TV_Pixels.cginc"

            float4x4 _WorldToTable;
            float4 _TableView;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _Side)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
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
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                // The normals are for the model as it's shown, so they only need turning.
                o.normal = v.normal.x * normalize(unity_ObjectToWorld._m00_m10_m20) + v.normal.y * normalize(unity_ObjectToWorld._m01_m11_m21)
                    + v.normal.z * normalize(unity_ObjectToWorld._m02_m12_m22);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed4 c = UNITY_ACCESS_INSTANCED_PROP(Props, _Side);
                c.rgb *= 0.6 + 0.4 * saturate(dot(normalize(i.normal), normalize(_WorldSpaceCameraPos - i.world)));
                c.a *= _BEHIND * ViewShare(mul(_WorldToTable, float4(i.world, 1)).xyz, _TableView);
                clip(c.a - 0.002);
                return c;
            }
            ENDCG
        }
    }
}
