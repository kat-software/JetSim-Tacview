// The panel behind a label: see-through white with a border in the aircraft's colour, and bars for its health, fuel and advantage. A quad,
// 1 unit across, scaled to size. Its edges fade over a pixel; see TV_Pixels.cginc. TV_Player's labels are placed and turned
// towards the viewer here; see TV_Placement.cginc.
Shader "KatSoftware/JetSim/Tacview/Label"
{
    Properties
    {
        _Color ("Border", Color) = (1, 1, 1, 1)
        _Fill ("Fill", Color) = (1, 1, 1, 0.65)
        _Border ("Border width, in metres", Float) = 0.0014
        _Corner ("Corner radius, in metres", Float) = 0.004
        [HideInInspector] _BarOpacity ("Bars' opacity", Float) = 1
        [HideInInspector] _Bars ("Health, its middle, fuel, its middle. Negative for none", Vector) = (-1, 0, -1, 0)
        [HideInInspector] _BarHalf ("Half a bar's height, of the panel's", Float) = 0
        [HideInInspector] _AdvantageBar ("Advantage from -1 to 1, its middle. A negative middle for none", Vector) = (0, -1, 0, 0)
        [HideInInspector] _TVVehicle ("The vehicle TV_Player places it over, or -1", Float) = -1
        [HideInInspector] _TVRise ("How far over it, in map units", Float) = 0
        [HideInInspector] _TVOther ("Halfway to this vehicle, or -1", Float) = -1
    }

    SubShader
    {
        // Over the models, trails and lines, and before any UI, which covers what's behind it. The text is drawn after it. It
        // writes depth, and marks where it is with the stencil's bit 16, so the text of a label behind it shows through only as
        // much as the panel is see-through. See TV_Text.
        Tags { "Queue" = "Transparent-2" "IgnoreProjector" = "True" "RenderType" = "Transparent" "DisableBatching" = "True" }
        Cull Off
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

        CGINCLUDE
        #include "TV_Pixels.cginc"
        #include "TV_Placement.cginc"

        fixed4 _Fill;
        float _Border;
        float _Corner;
        float _BarOpacity;
        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Bars)
            UNITY_DEFINE_INSTANCED_PROP(float, _BarHalf)
            UNITY_DEFINE_INSTANCED_PROP(float4, _AdvantageBar)
            UNITY_DEFINE_INSTANCED_PROP(float, _TVVehicle)
            UNITY_DEFINE_INSTANCED_PROP(float, _TVRise)
            UNITY_DEFINE_INSTANCED_PROP(float, _TVOther)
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
            nointerpolation float share : TEXCOORD2; // Of its vehicle that's in view.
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
            float4x4 objectToWorld = mul(TV_LabelPlacement(UNITY_ACCESS_INSTANCED_PROP(Props, _TVVehicle), UNITY_ACCESS_INSTANCED_PROP(Props, _TVOther),
                UNITY_ACCESS_INSTANCED_PROP(Props, _TVRise), o.share),
                unity_ObjectToWorld);
            float2 size = float2(length(objectToWorld._m00_m10_m20), length(objectToWorld._m01_m11_m21));
            // A pixel bigger, for the outside of its soft edge.
            float pixel = WorldPerPixel(max(UnityWorldToClipPos(mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz).w, 1e-4));
            float2 place = v.vertex.xy * size + sign(v.vertex.xy) * (_GROWN * pixel);
            o.pos = UnityWorldToClipPos(mul(objectToWorld, float4(place / max(size, 1e-6), v.vertex.z, 1)).xyz);
            if (o.share <= 0) o.pos = float4(0, 0, 0, 1);
            o.place = place;
            o.halfSize = size * 0.5;
            return o;
        }

        // How far inside a rounded rectangle.
        float Inside(float2 place, float2 halfSize, float corner)
        {
            float2 q = abs(place) - halfSize + corner;
            return corner - length(max(q, 0)) - min(max(q.x, q.y), 0);
        }

        // How much of a pixel a bar covers. Its rounded edge, and across its height as much of the pixel as it fills, so a bar
        // thinner than a pixel is faint instead of half there.
        float BarCoverage(float2 place, float2 halfBar, float pixel)
        {
            float rounded = saturate(Inside(place, halfBar, halfBar.y * 0.35) / pixel + 0.5);
            float across = saturate((min(place.y + 0.5 * pixel, halfBar.y) - max(place.y - 0.5 * pixel, -halfBar.y)) / pixel);
            return min(rounded, across);
        }

        // A bar over what's there so far.
        void Bar(inout fixed4 c, v2f i, float pixel, float share, float middle, float halfHeight, fixed3 color, fixed3 empty)
        {
            if (share < 0) return;
            float2 halfBar = float2(i.halfSize.x - _Corner, halfHeight * 2 * i.halfSize.y);
            float2 place = float2(i.place.x, i.place.y - (middle * 2 - 1) * i.halfSize.y);
            float there = BarCoverage(place, halfBar, pixel) * _BarOpacity;
            float filled = saturate((share * 2 * halfBar.x - (place.x + halfBar.x)) / pixel + 0.5);
            fixed3 bar = lerp(empty, color, filled);
            float alpha = there + c.a * (1 - there);
            c.rgb = alpha > 1e-4 ? (bar * there + c.rgb * c.a * (1 - there)) / alpha : bar;
            c.a = alpha;
        }

        // A bar over what's there so far, filled from one place across it to another, from -1 on its left to 1 on its right.
        void FilledBar(inout fixed4 c, v2f i, float pixel, float from, float to, float middle, float halfHeight, fixed3 color, fixed3 empty)
        {
            float2 halfBar = float2(i.halfSize.x - _Corner, halfHeight * 2 * i.halfSize.y);
            float2 place = float2(i.place.x, i.place.y - (middle * 2 - 1) * i.halfSize.y);
            float there = BarCoverage(place, halfBar, pixel) * _BarOpacity;
            float filled = saturate((place.x - from * halfBar.x) / pixel + 0.5) * saturate((to * halfBar.x - place.x) / pixel + 0.5);
            fixed3 bar = lerp(empty, color, filled);
            float alpha = there + c.a * (1 - there);
            c.rgb = alpha > 1e-4 ? (bar * there + c.rgb * c.a * (1 - there)) / alpha : bar;
            c.a = alpha;
        }

        fixed4 frag(v2f i) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            // Seen from the side, a pixel is more of it one way than the other.
            float inside = Inside(i.place, i.halfSize, _Corner);
            float pixel = max(length(float2(ddx(inside), ddy(inside))), 1e-7);
            float flat_ = max(length(fwidth(i.place)) * 0.7, 1e-7);
            // How much of the pixel is border, and how much is inside it. A border thinner than a pixel is only as faint as it's thin.
            float near_ = inside - 0.5 * pixel, far_ = inside + 0.5 * pixel;
            float border = saturate((min(far_, _Border) - max(near_, 0)) / pixel);
            float fill = saturate((far_ - max(near_, _Border)) / pixel);
            fixed4 edge = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            float alpha = edge.a * border + _Fill.a * fill;
            fixed4 c = fixed4(alpha > 1e-4 ? (edge.rgb * (edge.a * border) + _Fill.rgb * (_Fill.a * fill)) / alpha : edge.rgb, alpha);
            float4 bars = UNITY_ACCESS_INSTANCED_PROP(Props, _Bars);
            float barHalf = UNITY_ACCESS_INSTANCED_PROP(Props, _BarHalf);
            fixed3 health = bars.x > 0.6 ? fixed3(0.1, 0.5, 0.17) : bars.x > 0.3 ? fixed3(0.72, 0.45, 0) : fixed3(0.75, 0.1, 0.08);
            fixed3 fuel = bars.z > 0.25 ? fixed3(0.1, 0.36, 0.72) : bars.z > 0.1 ? fixed3(0.72, 0.45, 0) : fixed3(0.75, 0.1, 0.08);
            float4 advantage = UNITY_ACCESS_INSTANCED_PROP(Props, _AdvantageBar);
            // Green offensive, red defensive and grey neutral, as TV_Player._CLEAR_ADVANTAGE splits them.
            fixed3 side = advantage.x >= 0.25 ? fixed3(0.1, 0.5, 0.17) : advantage.x <= -0.25 ? fixed3(0.75, 0.1, 0.08) : fixed3(0.42, 0.44, 0.48);
            fixed3 empty = fixed3(0.13, 0.14, 0.16);
            #ifndef UNITY_COLORSPACE_GAMMA
            empty = GammaToLinearSpace(empty);
            health = GammaToLinearSpace(health);
            fuel = GammaToLinearSpace(fuel);
            side = GammaToLinearSpace(side);
            #endif
            Bar(c, i, flat_, bars.x, bars.y, barHalf, health, empty);
            Bar(c, i, flat_, bars.z, bars.w, barHalf, fuel, empty);
            // From the middle, right when it's offensive and left when it's defensive.
            if (advantage.y >= 0) FilledBar(c, i, flat_, min(advantage.x, 0), max(advantage.x, 0), advantage.y, barHalf, side, empty);
            c.a *= i.share;
            clip(c.a - 0.004);
            return c;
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
            // Clears bit 64, as it writes depth, and sets bit 16.
            Stencil
            {
                Ref 16
                WriteMask 80
                Pass Replace
            }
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
    }
}
