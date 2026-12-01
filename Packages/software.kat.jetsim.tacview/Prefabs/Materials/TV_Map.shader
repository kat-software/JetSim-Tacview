// The table's terrain, where all of it shows. TV_Player sets where that is, and draws the rest, which fades out, with the Map
// Rim shader, which can't be drawn this early. It's the last
// opaque thing that's drawn, so what it hides can be dimmed instead; see TV_Pixels.cginc. It has no pass for lights
// other than the main one, vertex lights and light probes, since it's a lot of small triangles to draw again.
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
    }

    Fallback "Legacy Shaders/VertexLit"
}
