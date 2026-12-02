// Tracers: stretched billboards in one colour, never thinner or shorter than a pixel. One thinner than that is drawn a pixel
// across and as see-through as the part of the pixel it covers, so it doesn't break up as it flies. Its sides and ends fade
// over a pixel. The particle system gives each corner the particle's centre and velocity, so the corner can be moved out
// along the tracer's own width and length: see TV_TableBuilder.Stretched. The centre is at the tracer's front, and its
// length is a set number of widths, so a corner at the front knows how long it is too. See TV_Pixels.cginc.
Shader "KatSoftware/JetSim/Tacview/Tracer"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _LengthScale ("Length, in widths, as the renderer's", Float) = 10
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        CGINCLUDE
        #include "TV_Pixels.cginc"

        fixed4 _Color;
        float _LengthScale;
        float4x4 _WorldToTable;
        float4 _TableView;

        // The streams are Position, Color, UV, Center and Velocity, in that order.
        struct appdata
        {
            float4 vertex : POSITION;
            fixed4 color : COLOR;
            float4 uv : TEXCOORD0; // The centre's x and y in zw.
            float4 more : TEXCOORD1; // The centre's z, then the velocity.
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            fixed4 color : COLOR;
            float4 place : TEXCOORD0; // Pixels across and along from the middle, then half the width and length in pixels.
            float3 table_ : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 centre = mul(unity_ObjectToWorld, float4(v.uv.zw, v.more.x, 1)).xyz;
            float3 corner = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            float3 velocity = mul((float3x3)unity_ObjectToWorld, v.more.yzw);
            float speed = length(velocity);
            float3 offset = corner - centre;
            // Without a speed, the corner's own direction stands in for the length.
            float3 along = speed > 1e-6 ? velocity / speed : normalize(offset + 1e-9);
            float3 across = offset - along * dot(offset, along);
            float widthPart = length(across);
            float halfLengthPart = widthPart * _LengthScale;
            float lengthPart = dot(offset, along) + halfLengthPart; // From the middle.
            float3 middle = centre - along * halfLengthPart;
            float pixel = WorldPerPixel(max(UnityWorldToClipPos(middle).w, 1e-4));
            float halfWidth = widthPart / pixel, halfLength = halfLengthPart / pixel;
            float drawnWidth = DrawnHalf(halfWidth) + _GROWN, drawnLength = DrawnHalf(halfLength) + _GROWN;
            float3 side = widthPart > 1e-9 ? across / widthPart : 0;
            float end = lengthPart < 0 ? -1 : 1;
            // Which side, the same way round for all four corners, so it goes from -1 to 1 across.
            float sideSign = dot(across, cross(along, _WorldSpaceCameraPos - middle)) < 0 ? -1 : 1;
            float3 moved = middle + side * (drawnWidth * pixel) + along * (end * drawnLength * pixel);
            o.pos = UnityWorldToClipPos(moved);
            o.color = v.color * _Color;
            o.place = float4(sideSign * drawnWidth, end * drawnLength, halfWidth, halfLength);
            o.table_ = mul(_WorldToTable, float4(moved, 1)).xyz;
            return o;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            fixed4 c = i.color;
            c.a *= Coverage(i.place.z, i.place.x) * Coverage(i.place.w, i.place.y);
            c.a *= ViewShare(i.table_, _TableView);
            c.rgb *= c.a;
            return c;
        }

        fixed4 fragBehind(v2f i) : SV_Target
        {
            return frag(i) * _BEHIND; // Its colour has its alpha in it.
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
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
            #pragma fragment fragBehind
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
