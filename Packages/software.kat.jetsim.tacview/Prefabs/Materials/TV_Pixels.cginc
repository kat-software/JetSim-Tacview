// Sizes in pixels, for lines that are never thinner than one.
//
// Something thinner than a pixel is drawn a pixel wide and as see-through as the part of the pixel it would cover, so it
// keeps its place and its brightness instead of breaking up. Its edges fade over a pixel, half of it outside. The geometry
// is a whole pixel bigger than what's drawn, so with MSAA every sample of a pixel that shows any of it is inside.
#ifndef TV_PIXELS_INCLUDED
#define TV_PIXELS_INCLUDED

#include "UnityCG.cginc"

// The width comes from the projection, since _ScreenParams.x may be both eyes' in double-wide stereo.
float2 PixelsPerNdc() { return float2(abs(UNITY_MATRIX_P._m11 / UNITY_MATRIX_P._m00), 1) * (_ScreenParams.y * 0.5); }

// How much of the world a pixel is, at a clip position's depth.
float WorldPerPixel(float w) { return w / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y * 0.5); }

static const float _GROWN = 1; // Pixels.

// Half the width that's drawn for half a width, both in pixels.
float DrawnHalf(float halfPixels) { return max(halfPixels, 0.5); }

// How much of a pixel it covers, so many pixels from the middle of something half this wide.
float Coverage(float halfPixels, float distance)
{
    float drawn = DrawnHalf(halfPixels);
    return saturate(drawn + 0.5 - abs(distance)) * (halfPixels / drawn);
}

// How far inside an edge, as coverage, for a value that's 0 on it. Where it changes by more than this in a pixel, such as
// where what's drawn turns away, the edge isn't any softer.
float EdgeCoverage(float inside, float most) { return saturate(inside / clamp(length(float2(ddx(inside), ddy(inside))), 1e-9, most) + 0.5); }

// What the terrain would hide is drawn dimmed instead, in a pass of its own. The terrain is the last opaque thing that's
// drawn, and sets the stencil's bit 64 where it's in front of the rest; what writes depth over it clears it again. So the
// pass draws what's further away than that, and still not what a wall or a player hides.
static const float _BEHIND = 0.6; // Of its alpha.

// How much of something on the table shows at a place on it: all in the middle, and none from the view's radius on. The
// view is the radius, how much of it fades, and whether there is one.
float ViewShare(float3 table_, float4 view)
{
    float share = saturate((view.x - length(table_.xz)) / max(view.y, 1e-5));
    share = share * share * (3 - 2 * share);
    return view.z > 0 ? share : 1;
}

// The part of what a pixel shows that's within the edges of something from -1 to 1, so many pixels from its middle, where
// the edges start at edge and go to 1.
float EdgesShare(float distance, float drawn, float edge)
{
    float2 ends = clamp(float2(distance - 0.5, distance + 0.5) / drawn, -1, 1);
    float2 inEdges = sign(ends) * max(abs(ends) - edge, 0);
    return saturate((inEdges.y - inEdges.x) / max(ends.y - ends.x, 1e-5));
}

// The part of a pixel this wide that's dash, on a line from 0 to its end, where dashes and gaps are each half of 1.
float DashCoverage(float along, float pixel, float end)
{
    pixel = max(pixel, 1e-5);
    float2 ends = clamp(float2(along - 0.5 * pixel, along + 0.5 * pixel), 0, end);
    float2 dashed = floor(ends) * 0.5 + min(frac(ends), 0.5);
    return saturate((dashed.y - dashed.x) / pixel);
}

#endif
