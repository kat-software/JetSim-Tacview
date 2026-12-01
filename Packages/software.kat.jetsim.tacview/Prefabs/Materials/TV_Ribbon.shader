// The trail behind each aircraft, like Tacview's: the last part of its flight, as wide as its wings and banked with them,
// in its side's light colour on top and dark one underneath. The mesh has both edges of the trail at the aircraft's place,
// with a normal out to the wing tip. uv is the time and the bottom colour as one number, negative where the front of the
// mesh is the bottom. The colour is the top's, with which edge it is in alpha. It's drawn after the aircraft, and where it's
// inside its own, a little further back. Its tangent is the way it was flown, for how wide one seen edge on is on the
// screen, and w how far that moved a wing tip by turning; see TV_Pixels.cginc for the anti-aliasing.
Shader "KatSoftware/JetSim/Tacview/Ribbon"
{
    Properties
    {
        _Alpha ("Alpha at the aircraft", Range(0, 1)) = 0.95
        _Edge ("Where the light edge underneath starts", Range(0, 1)) = 0.79
        _MinHalfWidth ("Least half width, in table units", Float) = 0.0006
        [HideInInspector] _WidthScale ("How much wider than real", Float) = 1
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
        float _Edge;
        float _MinHalfWidth;
        float _MapScale; // Table units per metre.
        float _WidthScale;
        float _Now;
        float _Length; // Seconds.
        float4x4 _WorldToTable;
        float4 _TableView;
        static const float _NEAR = 0.3; // Seconds behind the aircraft that are all the way back,
        static const float _FAR = 0.8; // and that aren't any more.
        static const float _BACK = 1.3; // Half widths.

        struct appdata
        {
            float4 vertex : POSITION;
            float3 normal : NORMAL;
            float4 tangent : TANGENT;
            float2 uv : TEXCOORD0;
            fixed4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            float4 color : COLOR; // The top's.
            float time : TEXCOORD0;
            float3 table : TEXCOORD1;
            UNITY_FOG_COORDS(2)
            nointerpolation float4 bottom : TEXCOORD3; // And whether the front is the top.
            float3 across : TEXCOORD4; // Pixels from the middle, half of what's drawn, and 1, times w, so they're straight on the screen.
            float cover : TEXCOORD5; // How much of what's drawn it covers.
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            v.normal *= _WidthScale;
            float halfWidth = length(v.normal);
            float widened = max(halfWidth, _MinHalfWidth / max(_MapScale, 1e-9));
            float3 local = v.vertex.xyz + v.normal * (widened / max(halfWidth, 1e-6));
            float4 world = mul(unity_ObjectToWorld, float4(local, 1));
            o.pos = UnityWorldToClipPos(world.xyz);

            // Half its width on the screen, straight across the way it goes there. It's grown to a pixel, and by the
            // pixel around it. Along the way it goes, the edge stays where it is. One that turns more than it flies, such
            // as in a spin, has edges that go some other way, so it only gets the pixel around it, along its wings.
            float4 middle = UnityWorldToClipPos(mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz);
            float edge = v.color.a * 2 - 1;
            o.across = float3(edge * 2, 1, 1);
            o.cover = 1;
            if (min(middle.w, o.pos.w) > 1e-3)
            {
                float2 perNdc = PixelsPerNdc();
                float2 middlePixels = middle.xy / middle.w * perNdc;
                float2 out_ = o.pos.xy / o.pos.w * perNdc - middlePixels;
                float4 ahead = mul(UNITY_MATRIX_VP, float4(mul((float3x3)unity_ObjectToWorld, v.tangent.xyz), 0));
                float2 way = (ahead.xy * middle.w - middle.xy * ahead.w) * perNdc;
                float wayLength = length(way);
                way = wayLength > 1e-12 ? way / wayLength : 0;
                float2 side = wayLength > 1e-12 ? float2(-way.y, way.x) : out_ / max(length(out_), 1e-6);
                float signedHalf = dot(out_, side);
                float halfPixels = abs(signedHalf);
                float drawn = DrawnHalf(halfPixels);
                float2 straight = side * ((signedHalf > 0 || (signedHalf == 0 && edge > 0) ? 1 : -1) * (drawn + _GROWN) - signedHalf);
                float2 along = out_ / max(length(out_), 1e-6) * _GROWN;
                float flies = saturate(2 - 2 * v.tangent.w / max(length(v.tangent.xyz), 1e-6));
                float outPixels = length(out_);
                // Nor has one that's looked at along the way it goes, which hardly goes anywhere on the screen.
                flies *= saturate(2 * wayLength / (middle.w * middle.w) / max(outPixels, 1e-3) - 1);
                out_ += lerp(along, straight, flies);
                o.pos.xy = (middlePixels + out_) / perNdc * o.pos.w;
                float half_ = max(lerp(outPixels, drawn, flies), 0.5);
                o.across = float3(edge * (half_ + _GROWN), half_, 1) * o.pos.w;
                o.cover = lerp(1, halfPixels / drawn, flies);
            }
            // Its tangent is metres a frame. Standing still, it's as long as a point, and it'd be grown to a pixel.
            o.cover *= saturate((length(v.tangent.xyz) + v.tangent.w) * 2);
            o.table = mul(_WorldToTable, world).xyz;
            o.time = v.uv.x;
            // So its own aircraft isn't covered by it. Only there, or trails near the ground would be under it.
            float back = _BACK * saturate((_FAR - (_Now - v.uv.x)) / (_FAR - _NEAR)) * length(mul((float3x3)unity_ObjectToWorld, v.normal));
            float4 further = UnityWorldToClipPos(world.xyz + normalize(world.xyz - _WorldSpaceCameraPos) * back);
            o.pos.z = further.z / further.w * o.pos.w;
            float code = abs(v.uv.y);
            float3 bottom = float3(floor(code / 65536), fmod(floor(code / 256), 256), fmod(code, 256)) / 255;
            float3 top = v.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            bottom = GammaToLinearSpace(bottom);
            top = GammaToLinearSpace(top);
            #endif
            o.bottom = float4(bottom, v.uv.y >= 0 ? 1 : -1);
            o.color = float4(top, 1);
            UNITY_TRANSFER_FOG(o, o.pos);
            return o;
        }

        fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float age = _Now - i.time;
            // Not from how it changes in this triangle, which the next one of a trail that twists doesn't agree with.
            float2 across = i.across.xy / i.across.z;
            float alpha = saturate(across.y + 0.5 - abs(across.x)) * saturate(i.cover) * EdgeCoverage(age, 0.1);
            alpha *= ViewShare(i.table.xyz, _TableView);
            alpha *= _Alpha * saturate(1 - age / _Length);
            clip(alpha - 0.002);
            // Underneath, the edges are the top's colour, as if it wrapped around.
            bool top = facing * i.bottom.w > 0;
            float edge = top ? 1 : EdgesShare(across.x, across.y, _Edge);
            fixed4 c = fixed4(lerp(i.bottom.rgb, i.color.rgb, edge), alpha);
            UNITY_APPLY_FOG(i.fogCoord, c);
            return c;
        }

        fixed4 fragBehind(v2f i, fixed facing : VFACE) : SV_Target
        {
            fixed4 c = frag(i, facing);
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
            #pragma multi_compile_fog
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
            #pragma multi_compile_fog
            ENDCG
        }
    }
}
