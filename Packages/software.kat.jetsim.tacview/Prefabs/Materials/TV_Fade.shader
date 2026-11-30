// Legacy Shaders/Transparent/Diffuse with its colour per instance, so models and explosions that fade through a
// MaterialPropertyBlock are still drawn together, and with depth, so a model's near parts hide its far ones. It's before
// the trails and lines, so those show where they're nearer. It isn't a surface shader because those never write depth when
// they blend.
Shader "KatSoftware/JetSim/Tacview/Fade"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture (alpha fades it)", 2D) = "white" {}
        [ToggleUI] _ZWrite ("Write depth", Float) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-4" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        LOD 200
        ColorMask RGB

        CGINCLUDE
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #include "AutoLight.cginc"
        #include "UnityStandardUtils.cginc"

        sampler2D _MainTex;
        float4 _MainTex_ST;
        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct appdata
        {
            float4 vertex : POSITION;
            float3 normal : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float3 world : TEXCOORD2;
            half3 ambient : TEXCOORD3;
            UNITY_FOG_COORDS(4)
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
            o.uv = TRANSFORM_TEX(v.uv, _MainTex);
            o.normal = UnityObjectToWorldNormal(v.normal);
            o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            #ifdef UNITY_PASS_FORWARDBASE
                #ifdef VERTEXLIGHT_ON
                    o.ambient = Shade4PointLights(unity_4LightPosX0, unity_4LightPosY0, unity_4LightPosZ0, unity_LightColor[0].rgb, unity_LightColor[1].rgb,
                        unity_LightColor[2].rgb, unity_LightColor[3].rgb, unity_4LightAtten0, o.world, o.normal);
                #endif
                o.ambient = ShadeSHPerVertex(o.normal, o.ambient);
            #endif
            UNITY_TRANSFER_FOG(o, o.pos);
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            fixed4 c = tex2D(_MainTex, i.uv) * UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            float3 normal = normalize(i.normal);
            UNITY_LIGHT_ATTENUATION(attenuation, i, i.world)
            fixed3 color = c.rgb * _LightColor0.rgb * (max(0, dot(normal, normalize(UnityWorldSpaceLightDir(i.world)))) * attenuation);
            #ifdef UNITY_PASS_FORWARDBASE
                color += c.rgb * ShadeSHPerPixel(normal, i.ambient, i.world);
                UNITY_APPLY_FOG(i.fogCoord, color);
            #else
                UNITY_APPLY_FOG_COLOR(i.fogCoord, color, fixed4(0, 0, 0, 0));
            #endif
            return fixed4(color, c.a);
        }
        ENDCG

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            ZWrite [_ZWrite]
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile_fwdbase noshadowmask nodynlightmap nolightmap nodirlightmap noshadow
            ENDCG
        }

        Pass
        {
            Tags { "LightMode" = "ForwardAdd" }
            ZWrite Off
            Blend SrcAlpha One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile_fwdadd noshadow
            ENDCG
        }
    }

    Fallback "Legacy Shaders/Transparent/VertexLit"
}
