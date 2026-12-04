// The outline's depth, so an aircraft further away isn't drawn over it. It's further back than the outline by about the
// aircraft's size, or the aircraft's own far parts would be behind it too.
Shader "KatSoftware/JetSim/Tacview/Outline Depth"
{
    Properties
    {
        _Color ("Color (none at 0 alpha)", Color) = (1, 1, 1, 1)
        _Pixels ("Width, in pixels of a 1440 pixel high picture", Float) = 1.5
        _Most ("Most of half the model's length", Float) = 0.12
        [HideInInspector] _On ("On", Float) = 1
        _Back ("How much further back, in half lengths", Range(0, 2)) = 1
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it as, or -1", Float) = -1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-6" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Front
        ZWrite On
        ColorMask 0
        Stencil
        {
            WriteMask 64
            Pass Zero
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "TV_Outline.cginc"

            float _Back;
            float _On;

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

                float placed;
                float4x4 objectToWorld = OutlineObjectToWorld(placed);
                o.pos = OutlinePosition(v, objectToWorld);
                float3 world = mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz;
                world += normalize(world - _WorldSpaceCameraPos) * (_Back * HalfLength(v));
                float4 back = UnityWorldToClipPos(world);
                o.pos.z = back.z / back.w * o.pos.w;
                if (_On < 0.5 || placed <= 0) o.pos = float4(0, 0, 0, 1);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                clip(UNITY_ACCESS_INSTANCED_PROP(Props, _Color).a - 0.01);
                return 0;
            }
            ENDCG
        }
    }
}
