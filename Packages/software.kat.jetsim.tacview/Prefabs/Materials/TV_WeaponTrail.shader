// The line behind a missile or a bomb, like Tacview's: where it's been, the same width however it's turned. The mesh has both
// sides of the line at each of its places, in world metres, with a normal along the way it went. uv is the time and which
// side, and the colour is its launcher's. See TV_Pixels.cginc for the anti-aliasing.
Shader "KatSoftware/JetSim/Tacview/Weapon Trail"
{
    Properties
    {
        _Alpha ("Alpha at the weapon", Range(0, 1)) = 0.8
        _Width ("Width, in metres", Float) = 0.0009
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-4" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask RGB

        CGINCLUDE
        #include "TV_Pixels.cginc"

        float _Alpha;
        float _Width;
        float _Now;
        float _Length; // Seconds.
        float4x4 _WorldToTable;
        float4 _TableView;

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
            float3 color : COLOR;
            float3 table : TEXCOORD0;
            float age : TEXCOORD1;
            float3 side : TEXCOORD2; // Pixels from its middle, half its width in pixels, both times w so they're straight on the screen, and w.
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            o.pos = UnityWorldToClipPos(world);
            float w = max(o.pos.w, 1e-4);
            float4 ahead = mul(UNITY_MATRIX_VP, float4(mul((float3x3)unity_ObjectToWorld, v.normal), 0));
            float2 perNdc = PixelsPerNdc();
            float2 way = (ahead.xy * o.pos.w - o.pos.xy * ahead.w) * perNdc;
            float wayLength = length(way);
            way = wayLength > 1e-12 ? way / wayLength : float2(1, 0);
            float halfPixels = _Width * 0.5 / WorldPerPixel(w);
            float across = v.uv.y * (DrawnHalf(halfPixels) + _GROWN);
            o.pos.xy += float2(-way.y, way.x) * across / perNdc * o.pos.w;
            o.side = float3(across, halfPixels, 1) * w;
            o.age = _Now - v.uv.x;
            o.table = mul(_WorldToTable, float4(world, 1)).xyz;
            o.color = v.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            o.color = GammaToLinearSpace(o.color);
            #endif
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float alpha = Coverage(i.side.y / i.side.z, i.side.x / i.side.z) * EdgeCoverage(i.age, 0.1);
            alpha *= ViewShare(i.table.xyz, _TableView);
            alpha *= _Alpha * saturate(1 - i.age / _Length);
            clip(alpha - 0.002);
            return fixed4(i.color, alpha);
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
            #pragma fragment frag
            #pragma target 3.0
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
            #pragma target 3.0
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
