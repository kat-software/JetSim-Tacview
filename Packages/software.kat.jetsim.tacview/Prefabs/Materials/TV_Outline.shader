// A white line around an aircraft, like Tacview's: a soft line along each edge of the model where it turns from facing the
// viewer to facing away. The model is drawn over it, so only what's outside shows. TV_OutlineBaker makes the meshes, and
// TV_Pixels.cginc has the anti-aliasing.
Shader "KatSoftware/JetSim/Tacview/Outline"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Pixels ("Width, in pixels of a 1440 pixel high picture", Float) = 1.5
        _Most ("Most of half the model's length", Float) = 0.12
        [HideInInspector] _On ("On", Float) = 1
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it as, or -1", Float) = -1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-7" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask RGB

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "TV_Outline.cginc"

            float _On;
            float4x4 _WorldToTable;
            float4 _TableView;
            static const float _SHORT = 1.2; // How many lines over each other are as strong as one.
            static const float _OUTLINE_FADE = 5; // Times as fast as its model, which it would show through. TV_Player's.

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 place : TEXCOORD0; // Pixels along the edge and across it, and 1, times w, so they're straight on the screen.
                nointerpolation float3 size : TEXCOORD1; // The edge's length, half the line's width, and how strong it is.
                nointerpolation float share : TEXCOORD2; // Of it that's in view.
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

                float placed;
                float4x4 objectToWorld = OutlineObjectToWorld(placed);
                float3 world = mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz;
                // Only weapons' have a view. Aircraft's fade with their models, faster.
                o.share = ViewShare(mul(_WorldToTable, float4(world, 1)).xyz, _TableView) * max(1 - (1 - placed) * _OUTLINE_FADE, 0);
                bool atEnd = abs(v.uv.y) > 1.5;
                float4 here = UnityWorldToClipPos(world);
                float4 there = UnityWorldToClipPos(mul(objectToWorld, float4(v.other, 1)).xyz);
                float4 start = atEnd ? there : here;
                float4 end = atEnd ? here : there;
                // Not where both faces face the same way. An edge with only one face, or with several, is always drawn; what's
                // inside the model is covered by it.
                float4 camera = mul(TV_Unplacement(UNITY_ACCESS_INSTANCED_PROP(Props, _TVVehicle)), float4(_WorldSpaceCameraPos, 1));
                float3 view = mul(unity_WorldToObject, camera).xyz - v.vertex.xyz;
                bool hidden = v.tangent.w > 0.5 && dot(view, v.normal) * dot(view, v.tangent.xyz) > 0;
                if (hidden || _On < 0.5 || placed <= 0 || min(start.w, end.w) < 1e-3)
                {
                    o.pos = float4(0, 0, 0, 1);
                    return o;
                }

                float2 perNdc = PixelsPerNdc();
                float2 from = start.xy / start.w * perNdc;
                float2 along = end.xy / end.w * perNdc - from;
                float edgeLength = length(along);
                along = edgeLength > 1e-4 ? along / edgeLength : float2(1, 0);
                float halfWidth = OutlinePixels(v, 0.5 * (start.w + end.w));
                float grown = DrawnHalf(halfWidth) + _GROWN;
                float2 place = float2(atEnd ? edgeLength + grown : -grown, (v.uv.y > 0 ? 1 : -1) * grown);
                o.pos = float4((from + along * place.x + float2(-along.y, along.x) * place.y) / perNdc * here.w, here.zw);
                o.place = float3(place, 1) * here.w;
                // Short edges' lines lie over each other, so each is fainter, or fine details would be too bright.
                o.size = float3(edgeLength, halfWidth, saturate(_SHORT / (1 + 2 * DrawnHalf(halfWidth) / max(edgeLength, 1e-4))));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 place = i.place.xy / i.place.z;
                // Round ends, so the lines of two edges meet.
                float past = max(max(-place.x, place.x - i.size.x), 0);
                fixed4 c = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
                c.a *= Coverage(i.size.y, length(float2(past, place.y))) * i.size.z * i.share;
                clip(c.a - 0.002);
                return c;
            }
            ENDCG
        }
    }
}
