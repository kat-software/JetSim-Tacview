// The table's terrain, where all of it shows. TV_Player sets where that is, and draws the rest, which fades out, with the Map
// Rim shader, which can't be drawn this early. It's the last
// opaque thing that's drawn, so what it hides can be dimmed instead; see TV_Pixels.cginc. It has no pass for lights
// other than the main one, vertex lights and light probes, since it's a lot of small triangles to draw again. Its shadows
// and its depth are cut off where it is, so what's past the view casts no shadow on the table or the room, and isn't in
// the depth that the main light's shadows are worked out from.
Shader "KatSoftware/JetSim/Tacview/Map"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+500" "RenderType" = "Opaque" "DisableBatching" = "True" }
        LOD 200
        Stencil
        {
            Ref 64
            WriteMask 64
            Pass Replace
        }

        CGPROGRAM
        #pragma surface surf Lambert noforwardadd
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
            if (_TableView.z > 0)
            {
                float3 p = mul(_WorldToTable, float4(i.worldPos, 1)).xyz;
                clip(_TableView.x - _TableView.y - length(p.xz));
            }
            fixed4 c = tex2D(_MainTex, i.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Alpha = 1;
        }
        ENDCG

        // The fallback's would cast the whole map's shadow.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4x4 _WorldToTable;
            float4 _TableView;

            struct v2f
            {
                V2F_SHADOW_CASTER;
                float3 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                if (_TableView.z > 0)
                {
                    float3 p = mul(_WorldToTable, float4(i.world, 1)).xyz;
                    clip(_TableView.x - _TableView.y - length(p.xz));
                }
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }

    Fallback "Legacy Shaders/VertexLit"
}
