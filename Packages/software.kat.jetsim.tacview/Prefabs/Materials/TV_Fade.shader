// Legacy Shaders/Transparent/Diffuse with its colour per instance, so models and explosions that fade through a
// MaterialPropertyBlock are still drawn together, and with depth, so a model's near parts hide its far ones. It's before
// the trails and lines, so those show where they're nearer. It isn't a surface shader because those never write depth when
// they blend. Only the main light, vertex lights and light probes light it: another pass per light would split its batches.
// TV_Player's aircraft are placed here; see TV_Placement.cginc.
Shader "KatSoftware/JetSim/Tacview/Fade"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture (alpha fades it)", 2D) = "white" {}
        _Opacity ("Opacity, on top of the colour's, so a see-through part fades with its model", Range(0, 1)) = 1
        [ToggleUI] _ZWrite ("Write depth", Float) = 1
        [ToggleUI] _Behind ("Show through the terrain (what writes depth has its outline for that)", Float) = 0
        [Enum(Keep,0,Zero,1)] _StencilPass ("Stencil (Zero for what writes depth)", Float) = 1
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it as, or -1", Float) = -1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-5" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        LOD 200
        ColorMask RGB

        CGINCLUDE
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #include "AutoLight.cginc"
        #include "UnityStandardUtils.cginc"
        #include "TV_Pixels.cginc"
        #include "TV_Placement.cginc"

        float _Behind;
        float _Opacity;
        float4x4 _WorldToTable;
        float4 _TableView;
        sampler2D _MainTex;
        float4 _MainTex_ST;
        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_DEFINE_INSTANCED_PROP(float, _TVVehicle)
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
            nointerpolation float share : TEXCOORD4; // Of the vehicle that's in view.
            UNITY_FOG_COORDS(5)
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
            float4x4 placement = TV_Placement(UNITY_ACCESS_INSTANCED_PROP(Props, _TVVehicle), o.share);
            o.world = mul(placement, mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1))).xyz;
            o.pos = o.share > 0 ? UnityWorldToClipPos(o.world) : float4(0, 0, 0, 1);
            o.uv = TRANSFORM_TEX(v.uv, _MainTex);
            o.normal = normalize(mul((float3x3)placement, UnityObjectToWorldNormal(v.normal)));
            #ifdef VERTEXLIGHT_ON
                o.ambient = Shade4PointLights(unity_4LightPosX0, unity_4LightPosY0, unity_4LightPosZ0, unity_LightColor[0].rgb, unity_LightColor[1].rgb,
                    unity_LightColor[2].rgb, unity_LightColor[3].rgb, unity_4LightAtten0, o.world, o.normal);
            #endif
            o.ambient = ShadeSHPerVertex(o.normal, o.ambient);
            UNITY_TRANSFER_FOG(o, o.pos);
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            fixed4 c = tex2D(_MainTex, i.uv) * UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            c.a *= _Opacity * i.share;
            c.a *= ViewShare(mul(_WorldToTable, float4(i.world, 1)).xyz, _TableView); // Only weapons' materials have a view.
            float3 normal = normalize(i.normal);
            UNITY_LIGHT_ATTENUATION(attenuation, i, i.world)
            fixed3 color = c.rgb * _LightColor0.rgb * (max(0, dot(normal, normalize(UnityWorldSpaceLightDir(i.world)))) * attenuation);
            color += c.rgb * ShadeSHPerPixel(normal, i.ambient, i.world);
            UNITY_APPLY_FOG(i.fogCoord, color);
            return fixed4(color, c.a);
        }

        v2f vertBehind(appdata v)
        {
            v2f o = vert(v);
            if (_Behind < 0.5) o.pos = float4(0, 0, 0, 1);
            return o;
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
            Tags { "LightMode" = "ForwardBase" }
            ZWrite [_ZWrite]
            Stencil
            {
                WriteMask 64
                Pass [_StencilPass]
            }
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile_fwdbase noshadowmask nodynlightmap nolightmap nodirlightmap noshadow
            ENDCG
        }

        // Where the terrain is in front of it. See TV_Pixels.cginc.
        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            ZTest Greater
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil
            {
                Ref 64
                ReadMask 64
                Comp Equal
            }
            CGPROGRAM
            #pragma vertex vertBehind
            #pragma target 3.5 // For TV_Placement.cginc.
            #pragma fragment fragBehind
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile_fwdbase noshadowmask nodynlightmap nolightmap nodirlightmap noshadow
            ENDCG
        }
    }

    Fallback "Legacy Shaders/Transparent/VertexLit"
}
