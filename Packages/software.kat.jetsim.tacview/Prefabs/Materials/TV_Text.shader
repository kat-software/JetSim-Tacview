// TextMeshPro's text for the table, from its distance field, also where the terrain or a label is in front of it. See
// TV_Pixels.cginc, and TV_Placement.cginc for where TV_Player's labels are.
Shader "KatSoftware/JetSim/Tacview/Text"
{
    Properties
    {
        [HDR] _FaceColor ("Face Color", Color) = (1, 1, 1, 1)
        _FaceDilate ("Face Dilate", Range(-1, 1)) = 0
        _MainTex ("Font Atlas", 2D) = "white" {}
        _TextureWidth ("Texture Width", Float) = 512
        _TextureHeight ("Texture Height", Float) = 512
        _GradientScale ("Gradient Scale", Float) = 5
        [HideInInspector] _OutlineWidth ("Outline Width", Float) = 0 // TextMeshPro reads these two.
        [HideInInspector] _OutlineSoftness ("Outline Softness", Float) = 0
        _WeightNormal ("Weight Normal", Float) = 0
        _WeightBold ("Weight Bold", Float) = 0.5
        _ScaleRatioA ("Scale Ratio A", Float) = 1
        _ScaleX ("Scale X", Float) = 1
        _ScaleY ("Scale Y", Float) = 1
        _Sharpness ("Sharpness", Range(-1, 1)) = 0
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it over, or -1", Float) = -1
        [HideInInspector] _TVRise ("How far over it, in map units", Float) = 0
        [HideInInspector] _TVOther ("Halfway to this vehicle, or -1", Float) = -1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-1" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        CGINCLUDE
        #include "TV_Pixels.cginc"
        #include "TV_Placement.cginc"

        sampler2D _MainTex;
        fixed4 _FaceColor;
        float _FaceDilate;
        float _TextureWidth;
        float _TextureHeight;
        float _GradientScale;
        float _WeightNormal;
        float _WeightBold;
        float _ScaleRatioA;
        float _Udon_TV_LabelSeeThrough; // How see-through labels are. TV_Player sets it.
        float _TVVehicle; // Each label's own text, so not per instance.
        float _TVRise;
        float _TVOther;

        struct appdata
        {
            float4 vertex : POSITION;
            fixed4 color : COLOR;
            float4 uv : TEXCOORD0;
            float4 uv1 : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            fixed4 color : COLOR;
            float3 uv : TEXCOORD0; // And how much bolder.
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float share;
            float4x4 objectToWorld = mul(TV_LabelPlacement(_TVVehicle, _TVOther, _TVRise, share), unity_ObjectToWorld);
            o.pos = share > 0 ? UnityWorldToClipPos(mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz) : float4(0, 0, 0, 1);
            o.color = v.color * _FaceColor;
            o.color.a *= share;
            // TextMeshPro says a letter is bold with a negative scale, which moved from one channel to another.
            float bold = min(v.uv1.y, v.uv.w) < 0;
            o.uv = float3(v.uv.xy, (lerp(_WeightNormal, _WeightBold, bold) / 4 + _FaceDilate) * _ScaleRatioA * 0.5);
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            // How far inside a letter, in the atlas's pixels, and how many of those a pixel on the screen is.
            float inside = (tex2D(_MainTex, i.uv.xy).a - 0.5 + i.uv.z) * 2 * _GradientScale;
            float2 across = float2(ddx(i.uv.x), ddy(i.uv.x)) * _TextureWidth;
            float2 up = float2(ddx(i.uv.y), ddy(i.uv.y)) * _TextureHeight;
            float pixel = sqrt(max(0.5 * (dot(across, across) + dot(up, up)), 1e-8));
            fixed4 c = i.color;
            c.a *= saturate(inside / pixel + 0.5);
            c.rgb *= c.a;
            clip(c.a - 0.002);
            return c;
        }

        fixed4 fragBehind(v2f i) : SV_Target
        {
            return frag(i) * _BEHIND; // Its colour has its alpha in it.
        }

        fixed4 fragBehindLabel(v2f i) : SV_Target
        {
            return frag(i) * _Udon_TV_LabelSeeThrough;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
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
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment fragBehind
            #pragma multi_compile_instancing
            ENDCG
        }

        // Where a label's panel is in front of it: see TV_Label. It's drawn over the panel, which is close enough to being under it.
        Pass
        {
            ZTest Greater
            ZWrite Off
            Stencil
            {
                Ref 16
                ReadMask 16
                Comp Equal
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment fragBehindLabel
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
