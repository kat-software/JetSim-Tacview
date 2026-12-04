// Where TV_Player's aircraft and their labels are, worked out per vertex instead of in Udon. The models and labels stay
// parked under the map root, and each renderer's _TVVehicle says whose curve moves it; -1, the default, leaves it where it
// is, as for weapons. Once per frame pair TV_Player writes every vehicle's curve, as it evaluates it in Udon, and its
// rotation at the pair's second frame into a texture; once per frame, how far along the pair the clock is. Only the table
// that's on view places its aircraft: these are the world's globals. Passes that include this need #pragma target 3.5,
// for Load.
#ifndef TV_PLACEMENT_INCLUDED
#define TV_PLACEMENT_INCLUDED

#include "UnityCG.cginc"

#define TV_PLACED_ROW_BITS 8 // TV_Player._PLACED_ROW is 1 << this: vehicles per row of the texture.
#define TV_PLACED_TEXELS 5 // TV_Player._PLACED_TEXELS: texels per vehicle.

// Per vehicle: its curve's x, y and z rows, each the s, s squared and s cubed coefficients and the start, in map root space, then its
// rotations at the pair's frames, in two slots that take turns being the first. A texture, not arrays: it reads the same
// on Quest, and holds any number.
Texture2D<float4> _Udon_TV_Placements;
float4 _Udon_TV_Powers; // s, s squared, s cubed and 1.
float4 _Udon_TV_Turns; // Which slot has the pair's first rotation: 0 or 1.
float4x4 _Udon_TV_MapToWorld;
float4x4 _Udon_TV_WorldToMap;
float4 _Udon_TV_View; // The view's radius and how much of it fades, in map units, and how much bigger the models are than they were made.

// VRChat's mirror camera, for the labels' turn in a mirror.
uniform float _VRChatMirrorMode;
uniform float3 _VRChatMirrorCameraPos;

// Between the eyes, so both eyes see a label turned the same way. In a mirror, the mirror's camera, which is that too; any
// other camera, such as VRChat's camera or drone, is its own. From cnlohr's shadertrixx.
float3 TV_ViewerCentre()
{
    #if defined(USING_STEREO_MATRICES)
        return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
    #else
        return _VRChatMirrorMode != 0 ? _VRChatMirrorCameraPos : _WorldSpaceCameraPos.xyz;
    #endif
}

// The viewer's up, the same for both eyes.
float3 TV_ViewerUp()
{
    #if defined(USING_STEREO_MATRICES)
        return unity_StereoMatrixInvV[0]._m01_m11_m21;
    #else
        return UNITY_MATRIX_I_V._m01_m11_m21;
    #endif
}

float4 TV_Texel(uint vehicle, uint texel)
{
    uint column = vehicle & ((1u << TV_PLACED_ROW_BITS) - 1u);
    return _Udon_TV_Placements.Load(int3(column * TV_PLACED_TEXELS + texel, vehicle >> TV_PLACED_ROW_BITS, 0));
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
float3 TV_Position(int vehicle)
{
    return float3(dot(TV_Texel(vehicle, 0), _Udon_TV_Powers), dot(TV_Texel(vehicle, 1), _Udon_TV_Powers), dot(TV_Texel(vehicle, 2), _Udon_TV_Powers));
}

float3x3 TV_Turn(int vehicle)
{
    float4 a = TV_Texel(vehicle, 3);
    float4 b = TV_Texel(vehicle, 4);
    bool second = _Udon_TV_Turns.x > 0.5;
    return TV_RotationMatrix(TV_Slerp(second ? b : a, second ? a : b, _Udon_TV_Powers.x));
}

// How much of it shows by where it is, as ViewShare in TV_Pixels.cginc: the whole model fades together.
float TV_Share(float3 position)
{
    float share = saturate((_Udon_TV_View.x - length(position.xz)) / max(_Udon_TV_View.y, 1e-5));
    return share * share * (3 - 2 * share);
}

// A zoom since the models were made bigger or smaller makes them this much bigger, so they needn't be made again.
float TV_Size()
{
    return _Udon_TV_View.z > 0 ? _Udon_TV_View.z : 1;
}

// What turns the parked renderer's world into where the vehicle is: out to map root space, turned, sized and moved there,
// and back. Shares are 1 for what isn't placed.
float4x4 TV_Placement(float vehicle, out float share)
{
    share = 1;
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    int i = (int)vehicle;
    float3 position = TV_Position(i);
    share = TV_Share(position);
    return mul(_Udon_TV_MapToWorld, mul(TV_Affine(TV_Turn(i) * TV_Size(), position), _Udon_TV_WorldToMap));
}

// Its inverse.
float4x4 TV_Unplacement(float vehicle)
{
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    int i = (int)vehicle;
    float3 position = TV_Position(i);
    float3x3 back = transpose(TV_Turn(i)) / TV_Size();
    return mul(_Udon_TV_MapToWorld, mul(TV_Affine(back, -mul(back, position)), _Udon_TV_WorldToMap));
}

// A label's: rise above its vehicle in map root space and face away from the viewer, upright where it can be. Seen from
// above, it tips back so it still faces them; seen from straight above, its top is the viewer's up. Halfway to another
// vehicle, as a distance is, it rises along its own up instead, so its middle stays on the line however it's turned. The
// parked label is at the map root, unturned.
float4x4 TV_LabelPlacement(float vehicle, float other, float rise, out float share)
{
    share = 1;
    if (vehicle < 0) return float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    float3 position = TV_Position((int)vehicle);
    share = TV_Share(position);
    if (other >= 0)
    {
        float3 there = TV_Position((int)other);
        share = min(share, TV_Share(there));
        position = (position + there) * 0.5;
    }
    float3 anchor = mul(_Udon_TV_MapToWorld, float4(position + float3(0, other >= 0 ? 0 : rise, 0), 1)).xyz;
    float3 x = _Udon_TV_MapToWorld._m00_m10_m20;
    float3 y = _Udon_TV_MapToWorld._m01_m11_m21;
    float scale = length(x);
    float3 upright = y / max(length(y), 1e-9);
    float3 forward = anchor - TV_ViewerCentre();
    float distance = length(forward);
    forward = distance > 1e-6 ? forward / distance : mul((float3x3)_Udon_TV_MapToWorld, float3(0, 0, 1)) / scale;
    // Upright, but turning to the viewer's up near straight above or below, where upright has no right way round.
    float3 hint = lerp(upright, TV_ViewerUp(), smoothstep(0.9, 0.999, abs(dot(forward, upright))));
    float3 right = cross(hint, forward);
    right = dot(right, right) > 1e-12 ? normalize(right) : x / scale;
    float3 up = cross(forward, right);
    if (other >= 0) anchor += up * (rise * scale);
    float3x3 turn = transpose(float3x3(right, up, forward));
    return mul(TV_Affine(turn * scale, anchor), _Udon_TV_WorldToMap);
}

#endif
