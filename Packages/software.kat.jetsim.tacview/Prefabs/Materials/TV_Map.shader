// The table's terrain, cut off at the table's edges. TV_Player sets where those are. It has no pass for lights
// other than the main one, vertex lights and light probes, since it's a lot of small triangles to draw again.
Shader "KatSoftware/JetSim/Tacview/Map"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _TableHalf ("Half the table's size, and whether to cut", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "DisableBatching" = "True" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert noforwardadd
        #pragma multi_compile_instancing

        sampler2D _MainTex;
        fixed4 _Color;
        float4x4 _WorldToTable;
        float4 _TableHalf; // Half the size along x and z, whether to cut, and the lowest height.

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
        };

        void surf(Input i, inout SurfaceOutput o)
        {
            if (_TableHalf.z > 0)
            {
                float3 p = mul(_WorldToTable, float4(i.worldPos, 1)).xyz;
                clip(min(min(_TableHalf.x - abs(p.x), _TableHalf.y - abs(p.z)), p.y - _TableHalf.w));
            }
            fixed4 c = tex2D(_MainTex, i.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Alpha = 1;
        }
        ENDCG
    }

    Fallback "Legacy Shaders/VertexLit"
}
