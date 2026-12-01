// Sprites/Default's look for tracers, flares and chaff, fading out at the edge of the view.
Shader "KatSoftware/JetSim/Tacview/Particle"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        CGINCLUDE
        #include "TV_Pixels.cginc"

        sampler2D _MainTex;
        float4 _MainTex_ST;
        fixed4 _Color;
        float4x4 _WorldToTable;
        float4 _TableView;

        struct appdata
        {
            float4 vertex : POSITION;
            fixed4 color : COLOR;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            fixed4 color : COLOR;
            float2 uv : TEXCOORD0;
            float3 table_ : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos = UnityObjectToClipPos(v.vertex);
            o.color = v.color * _Color;
            o.uv = TRANSFORM_TEX(v.uv, _MainTex);
            o.table_ = mul(_WorldToTable, mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1))).xyz;
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            fixed4 c = tex2D(_MainTex, i.uv) * i.color;
            c.a *= ViewShare(i.table_, _TableView);
            c.rgb *= c.a;
            return c;
        }

        fixed4 fragBehind(v2f i) : SV_Target
        {
            return frag(i) * _BEHIND; // Its colour has its alpha in it.
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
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
            #pragma fragment fragBehind
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
