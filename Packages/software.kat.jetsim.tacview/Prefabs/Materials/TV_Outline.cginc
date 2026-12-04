// What an outline's colour and depth share. The mesh has two parts: a quad per edge of the model, for the colour, and the
// model with smooth normals, for the depth.
#ifndef TV_OUTLINE_INCLUDED
#define TV_OUTLINE_INCLUDED

#include "TV_Pixels.cginc"
#include "TV_Placement.cginc"

float _Pixels;
float _Most;
UNITY_INSTANCING_BUFFER_START(Props)
    UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
    UNITY_DEFINE_INSTANCED_PROP(float, _TVVehicle)
UNITY_INSTANCING_BUFFER_END(Props)

struct appdata
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT; // An edge's other face's normal, and whether there's one other.
    float2 uv : TEXCOORD0; // Half the model's longest side, and an edge's side, times 2 at its end.
    float3 other : TEXCOORD1; // An edge's other end.
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// The renderer's matrix where TV_Player's placement puts it, and how much of its vehicle shows.
float4x4 OutlineObjectToWorld(out float share)
{
    return mul(TV_Placement(UNITY_ACCESS_INSTANCED_PROP(Props, _TVVehicle), share), unity_ObjectToWorld);
}

// Half the model's length in the world. Placing it only turns it.
float HalfLength(appdata v) { return v.uv.x * length(unity_ObjectToWorld._m00_m10_m20); }

// As wide in any resolution, at least a pixel and a half unless it's meant to be less, and never much of a small model.
float OutlinePixels(appdata v, float w)
{
    float pixels = max(_Pixels * _ScreenParams.y / 1440.0, min(_Pixels, 1.5));
    return min(pixels, _Most * HalfLength(v) / WorldPerPixel(w));
}

// The smooth model's, that much bigger.
float4 OutlinePosition(appdata v, float4x4 objectToWorld)
{
    float4 pos = UnityWorldToClipPos(mul(objectToWorld, float4(v.vertex.xyz, 1)).xyz);
    // The normals are for the model as it's shown, so they only need turning.
    float3 normal = v.normal.x * normalize(objectToWorld._m00_m10_m20) + v.normal.y * normalize(objectToWorld._m01_m11_m21)
        + v.normal.z * normalize(objectToWorld._m02_m12_m22);

    // Which way that goes on the screen, in pixels.
    float4 along = mul(UNITY_MATRIX_VP, float4(normal, 0));
    float2 perNdc = PixelsPerNdc();
    float2 way = (along.xy * pos.w - pos.xy * along.w) * perNdc;
    way /= max(length(way), 1e-6);

    pos.xy += way * (OutlinePixels(v, pos.w) / perNdc) * pos.w;
    return pos;
}

#endif
