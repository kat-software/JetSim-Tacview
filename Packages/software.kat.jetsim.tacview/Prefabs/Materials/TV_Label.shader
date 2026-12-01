// The panel behind a label: see-through white with a border in the aircraft's colour. A quad, 1 unit across, scaled to size.
Shader "KatSoftware/JetSim/Tacview/Label"
{
    Properties
    {
        _Color ("Border", Color) = (1, 1, 1, 1)
        _Fill ("Fill", Color) = (1, 1, 1, 0.65)
        _Border ("Border width, in metres", Float) = 0.0014
        _Corner ("Corner radius, in metres", Float) = 0.004
    }

    SubShader
    {
        // Over the models, trails and lines, and before any UI, which covers what's behind it. The text is drawn after it. It writes depth, so the text of a label behind it doesn't show through.
        Tags { "Queue" = "Transparent-2" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Fill;
            float _Border;
            float _Corner;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 place : TEXCOORD0; // Metres from the middle.
                float2 halfSize : TEXCOORD1;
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
                float2 size = float2(length(unity_ObjectToWorld._m00_m10_m20), length(unity_ObjectToWorld._m01_m11_m21));
                o.place = v.vertex.xy * size;
                o.halfSize = size * 0.5;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                // How far inside a rounded rectangle.
                float2 q = abs(i.place) - i.halfSize + _Corner;
                float inside = _Corner - length(max(q, 0)) - min(max(q.x, q.y), 0);
                clip(inside);
                return inside < _Border ? fixed4(UNITY_ACCESS_INSTANCED_PROP(Props, _Color).rgb, 1) : _Fill;
            }
            ENDCG
        }
    }
}
