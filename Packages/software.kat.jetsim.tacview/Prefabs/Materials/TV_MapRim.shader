// The table's terrain where it fades out, from where the Map shader stops. It's blended, so it's drawn after everything
// opaque and the sky, and its depth before its colour, so a hill doesn't show through the one in front of it.
Shader "KatSoftware/JetSim/Tacview/Map Rim"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-20" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        LOD 200

        Pass
        {
            ZWrite On
            ColorMask 0
            Stencil
            {
                Ref 64
                WriteMask 64
                Pass Replace
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4x4 _WorldToTable;
            float4 _TableView;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 p = mul(_WorldToTable, float4(i.world, 1)).xyz;
                float r = length(p.xz);
                // Not where it's hardly there, or it would hide what's behind it.
                clip(min(r - (_TableView.x - _TableView.y), _TableView.x - 0.1 * _TableView.y - r));
                return 0;
            }
            ENDCG
        }

        CGPROGRAM
        #pragma surface surf Lambert alpha:fade noforwardadd noshadow
        #pragma multi_compile_instancing

        sampler2D _MainTex;
        fixed4 _Color;
        float4x4 _WorldToTable;
        float4 _TableView;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
        };

        void surf(Input i, inout SurfaceOutput o)
        {
            float3 p = mul(_WorldToTable, float4(i.worldPos, 1)).xyz;
            float r = length(p.xz);
            clip(min(r - (_TableView.x - _TableView.y), _TableView.x - r));
            float share = saturate((_TableView.x - r) / max(_TableView.y, 1e-5));
            fixed4 c = tex2D(_MainTex, i.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Alpha = share * share * (3 - 2 * share);
        }
        ENDCG
    }

    Fallback Off
}
