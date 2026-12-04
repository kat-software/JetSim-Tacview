// Where TV_Player's aircraft and their labels are, worked out per vertex instead of in Udon. The models and labels stay
// parked under the map root, and each renderer's _TVVehicle says whose curve moves it; -1, the default, leaves it where it
// is, as for weapons and for models TV_Player still moves itself. Once per frame pair TV_Player uploads every vehicle's
// curve, as it evaluates it in Udon, and its rotations at the pair's two frames; once per frame, how far along the pair the
// clock is. So one table places its aircraft this way, and other tables in the world move theirs in Udon.
#ifndef TV_PLACEMENT_INCLUDED
#define TV_PLACEMENT_INCLUDED

#include "UnityCG.cginc"

#define TV_PLACED_MAX 1023 // TV_Player._PLACED_MAX.

// Columns 0 to 2 are the s, s squared and s cubed coefficients and column 3 the start, in map root space. Each array has a buffer of
// its own, or they wouldn't fit in one.
CBUFFER_START(TV_Curves)
    float4x4 _Udon_TV_Curves[TV_PLACED_MAX];
CBUFFER_END
CBUFFER_START(TV_TurnsFrom)
    float4 _Udon_TV_TurnsFrom[TV_PLACED_MAX]; // Rotations at the pair's first frame,
CBUFFER_END
CBUFFER_START(TV_TurnsTo)
    float4 _Udon_TV_TurnsTo[TV_PLACED_MAX]; // and at its second.
CBUFFER_END
float4 _Udon_TV_Powers; // s, s squared, s cubed and 1.
float4x4 _Udon_TV_MapToWorld;
float4x4 _Udon_TV_WorldToMap;
float4 _Udon_TV_View; // The view's radius and how much of it fades, in map units.

// VRChat's mirror camera, for the label's turn in a mirror.
uniform float _VRChatMirrorMode;
uniform float3 _VRChatMirrorCameraPos;

// Between the eyes, so both eyes see a label turned the same way. From cnlohr's shadertrixx.
float3 TV_ViewerCentre()
{
    #if defined(USING_STEREO_MATRICES)
        return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
    #else
        return _VRChatMirrorMode != 0 ? _VRChatMirrorCameraPos : _WorldSpaceCameraPos.xyz;
    #endif
}

// As Quaternion.Slerp: the short way round, and straight across when they're nearly the same.
float4 TV_Slerp(float4 a, float4 b, float s)
{
    float d = dot(a, b);
    if (d < 0)
    {
        b = -b;
        d = -d;
    }
    if (d > 0.9995) return normalize(lerp(a, b, s));
    float angle = acos(d);
    return normalize(a * sin((1 - s) * angle) + b * sin(s * angle));
}

float3x3 TV_RotationMatrix(float4 q)
{
    float3 q2 = q.xyz * 2;
    float xx = q.x * q2.x, yy = q.y * q2.y, zz = q.z * q2.z;
    float xy = q.x * q2.y, xz = q.x * q2.z, yz = q.y * q2.z;
    float wx = q.w * q2.x, wy = q.w * q2.y, wz = q.w * q2.z;
    return float3x3(
        1 - yy - zz, xy - wz, xz + wy,
        xy + wz, 1 - xx - zz, yz - wx,
        xz - wy, yz + wx, 1 - xx - yy);
}

// From map root space, a rotation and then a move.
float4x4 TV_Affine(float3x3 r, float3 t)
{
    return float4x4(
        r._m00, r._m01, r._m02, t.x,
        r._m10, r._m11, r._m12, t.y,
        r._m20, r._m21, r._m22, t.z,
        0, 0, 0, 1);
}

// A vehicle's place now, in map root space.
float3 TV_Position(int vehicle) { return mul(_Udon_TV_Curves[vehicle], _Udon_TV_Powers).xyz; }

// How much of it shows by where it is, as ViewShare in TV_Pixels.cginc: the whole model fades together.
float TV_Share(float3 position)
{
    float share = saturate((_Udon_TV_View.x - length(position.xz)) / max(_Udon_TV_View.y, 1e-5));
    return share * share * (3 - 2 * share);
}

// What turns the parked renderer's world into where the vehicle is: out to map root space, turned and moved there, and back.
// Shares are 1 for what isn't placed.
float4x4 TV_Placement(float vehicle, out float share)
{
    share = 1;
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    int i = (int)vehicle;
    float3 position = TV_Position(i);
    share = TV_Share(position);
    float3x3 turn = TV_RotationMatrix(TV_Slerp(_Udon_TV_TurnsFrom[i], _Udon_TV_TurnsTo[i], _Udon_TV_Powers.x));
    return mul(_Udon_TV_MapToWorld, mul(TV_Affine(turn, position), _Udon_TV_WorldToMap));
}

// Its inverse.
float4x4 TV_Unplacement(float vehicle)
{
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    int i = (int)vehicle;
    float3 position = TV_Position(i);
    float3x3 back = transpose(TV_RotationMatrix(TV_Slerp(_Udon_TV_TurnsFrom[i], _Udon_TV_TurnsTo[i], _Udon_TV_Powers.x)));
    return mul(_Udon_TV_MapToWorld, mul(TV_Affine(back, -mul(back, position)), _Udon_TV_WorldToMap));
}

// A label's: rise above its vehicle in map root space, upright, and facing away from the viewer. One turn for every label,
// with the map root standing in for each one's own place, as TV_Player did in Udon. The parked label is at the map root.
float4x4 TV_LabelPlacement(float vehicle, float rise, out float share)
{
    share = 1;
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    int i = (int)vehicle;
    float3 position = TV_Position(i);
    share = TV_Share(position);
    float3 anchor = mul(_Udon_TV_MapToWorld, float4(position + float3(0, rise, 0), 1)).xyz;
    float3 x = _Udon_TV_MapToWorld._m00_m10_m20;
    float scale = length(x);
    float3 away = _Udon_TV_MapToWorld._m03_m13_m23 - TV_ViewerCentre();
    away.y = 0;
    float3x3 turn;
    if (dot(away, away) > 0.0001)
    {
        float3 forward = normalize(away);
        turn = float3x3(forward.z, 0, forward.x, 0, 1, 0, -forward.x, 0, forward.z);
    }
    else
    {
        // Right on top of it, the map root's own turn.
        float3 y = _Udon_TV_MapToWorld._m01_m11_m21;
        float3 z = _Udon_TV_MapToWorld._m02_m12_m22;
        turn = transpose(float3x3(x / scale, y / max(length(y), 1e-9), z / max(length(z), 1e-9)));
    }
    return mul(TV_Affine(turn * scale, anchor), _Udon_TV_WorldToMap);
}

#endif
