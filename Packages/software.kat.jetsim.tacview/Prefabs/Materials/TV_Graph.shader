// The graph's lines, for a RawImage on the UI: all of them in one pass, from a float texture TV_Graph fills. Each row of
// pixels has a point of four aircraft, one in each channel, the samples evenly apart in time and wrapped around the row,
// and the last row's first pixel says how many samples there are, the lowest and highest value the chart shows, and which
// aircraft have a line. Its second says which column has the oldest sample, how far past the newest sample the right
// edge is, in samples, so the lines scroll smoothly between samples, the seconds between samples and the newest sample's
// place on their grid, so its time. Each line is drawn by its distance to the segments near the pixel, so it's as wide
// everywhere and its edges fade over a pixel. Under them is a grid, a line at round times and round values, which moves
// with the lines; its lines are a pixel wide at any size, by the same distances in pixels. Like Udonity's graph, Udon only
// writes numbers; the shader does the drawing.
Shader "KatSoftware/JetSim/Tacview/Graph"
{
    Properties
    {
        [PerRendererData] _MainTex ("Data", 2D) = "black" {}
        _Width ("Line width, in pixels", Float) = 2.5
        _GridOpacity ("Grid opacity", Range(0, 1)) = 0.12
        // Unity's UI sets these for masks.
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Width;
            float _GridOpacity;

            // TV_Graph's palette, in the same order.
            static const float3 _PALETTE[16] =
            {
                float3(0.35, 0.75, 1), float3(1, 0.45, 0.35), float3(0.5, 0.9, 0.4), float3(1, 0.8, 0.25),
                float3(0.8, 0.5, 1), float3(0.3, 0.95, 0.85), float3(1, 0.55, 0.8), float3(0.95, 0.95, 0.95),
                float3(0.2, 0.45, 1), float3(0.9, 0.25, 0.2), float3(0.25, 0.65, 0.25), float3(0.85, 0.6, 0.1),
                float3(0.55, 0.3, 0.85), float3(0.15, 0.7, 0.65), float3(0.85, 0.3, 0.55), float3(0.6, 0.6, 0.6),
            };
            static const int _REACH = 3; // Samples to either side whose segments are looked at.
            static const float _TIME_STEPS[10] = { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300 }; // Seconds between grid lines.
            static const float _GRID_LINES = 8; // At most, across, for the times; about 6 up for the values.
            static const float _CROWDED = 4; // Pixels apart where grid lines start to fade, gone at half this.

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            float4 Texel(float x, float row)
            {
                return tex2Dlod(_MainTex, float4((x + 0.5) * _MainTex_TexelSize.x, (row + 0.5) * _MainTex_TexelSize.y, 0, 0));
            }

            // A sample, counted from the oldest.
            float4 Sample(float x, float row, float oldest, float count)
            {
                float column = x + oldest;
                return Texel(column >= count ? column - count : column, row);
            }

            // Pixels from a point to a segment, both in pixels.
            float Distance(float2 p, float2 a, float2 b)
            {
                float2 ab = b - a;
                float t = saturate(dot(p - a, ab) / max(dot(ab, ab), 1e-6));
                return length(p - (a + ab * t));
            }

            // The first round time that leaves at most _GRID_LINES lines across.
            float TimeStep(float seconds)
            {
                float want = seconds / _GRID_LINES;
                [unroll]
                for (int k = 0; k < 10; k++)
                    if (_TIME_STEPS[k] >= want) return _TIME_STEPS[k];
                return ceil(want / 600) * 600;
            }

            // 1, 2 or 5 times a power of ten, for about six lines up.
            float ValueStep(float range)
            {
                float raw = range / 6;
                float power = pow(10, floor(log10(raw)));
                float m = raw / power;
                return power * (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10);
            }

            // How much of a pixel-wide grid line covers this pixel: its distance to the nearest one, in pixels, with lines
            // that are too close together faded out.
            float GridLine(float position, float spacing, float perPixel)
            {
                float pixels = abs(position - round(position / spacing) * spacing) / perPixel;
                float apart = spacing / perPixel;
                return saturate(1 - pixels) * saturate((apart - _CROWDED * 0.5) / (_CROWDED * 0.5));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 info = Texel(0, 4); // Samples, lowest, highest, which aircraft.
                float count = info.x;
                if (count < 2) return 0;
                // Pixels per unit of the chart, each way.
                float2 pixels = 1 / max(float2(length(float2(ddx(i.uv.x), ddy(i.uv.x))), length(float2(ddx(i.uv.y), ddy(i.uv.y)))), 1e-6);
                float2 here = i.uv * pixels;
                float span = count - 1;
                float range = max(info.z - info.y, 1e-6);
                int mask = (int)info.w;
                float4 where = Texel(1, 4); // The oldest sample's column, how far past the newest the right edge is, the seconds between samples, and the newest's place.
                float oldest = where.x;
                float past = where.y;
                int nearest = (int)floor(i.uv.x * span + past);

                // The grid, under the lines: the time and the value at this pixel, and how much of either a pixel is.
                float seconds = span * where.z;
                float time = (where.w + past) * where.z - (1 - i.uv.x) * seconds;
                float value = info.y + i.uv.y * range;
                float grid = max(GridLine(time, TimeStep(seconds), seconds / pixels.x), GridLine(value, ValueStep(range), range / pixels.y));
                float4 result = float4(1, 1, 1, 1) * (grid * _GridOpacity); // White, which is the same in either colour space.
                float half_ = _Width * 0.5;
                for (int group = 0; group < 4; group++)
                {
                    if (((mask >> (group * 4)) & 15) == 0) continue;
                    float4 nearestDistance = 1e6;
                    float4 before = Sample(clamp(nearest - _REACH, 0, span), group, oldest, count);
                    [unroll]
                    for (int k = -_REACH; k < _REACH; k++)
                    {
                        float x0 = clamp(nearest + k, 0, span);
                        float x1 = clamp(nearest + k + 1, 0, span);
                        float4 after = Sample(x1, group, oldest, count);
                        float ax = (x0 - past) / span * pixels.x, bx = (x1 - past) / span * pixels.x;
                        [unroll]
                        for (int c = 0; c < 4; c++)
                        {
                            float va = before[c], vb = after[c];
                            if (isnan(va) || isnan(vb)) continue;
                            float2 a = float2(ax, (va - info.y) / range * pixels.y);
                            float2 b = float2(bx, (vb - info.y) / range * pixels.y);
                            nearestDistance[c] = min(nearestDistance[c], Distance(here, a, b));
                        }
                        before = after;
                    }
                    [unroll]
                    for (int c = 0; c < 4; c++)
                    {
                        int row = group * 4 + c;
                        if (((mask >> row) & 1) == 0) continue;
                        float alpha = saturate(half_ + 0.5 - nearestDistance[c]);
                        float3 color = _PALETTE[row];
                        #ifndef UNITY_COLORSPACE_GAMMA
                        color = GammaToLinearSpace(color);
                        #endif
                        result = float4(color * alpha, alpha) + result * (1 - alpha);
                    }
                }
                return result * i.color.a;
            }
            ENDCG
        }
    }
}
