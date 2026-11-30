// Where an outline's mesh goes, for its colour and its depth.
#ifndef TV_OUTLINE_INCLUDED
#define TV_OUTLINE_INCLUDED

#include "UnityCG.cginc"

float _Pixels;
float _Most;
UNITY_INSTANCING_BUFFER_START(Props)
    UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
UNITY_INSTANCING_BUFFER_END(Props)

struct appdata
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0; // Half the model's longest side.
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f
{
    float4 pos : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

// Half the model's length in the world.
float HalfLength(appdata v) { return v.uv.x * length(unity_ObjectToWorld._m00_m10_m20); }

float4 OutlinePosition(appdata v)
{
    float4 pos = UnityObjectToClipPos(v.vertex);
    // The normals are for the model as it's shown, so they only need turning.
    float3 normal = v.normal.x * normalize(unity_ObjectToWorld._m00_m10_m20) + v.normal.y * normalize(unity_ObjectToWorld._m01_m11_m21)
        + v.normal.z * normalize(unity_ObjectToWorld._m02_m12_m22);

    // Which way that goes on the screen, in pixels.
    float4 along = mul(UNITY_MATRIX_VP, float4(normal, 0));
    float2 way = (along.xy * pos.w - pos.xy * along.w) * _ScreenParams.xy;
    way /= max(length(way), 1e-6);

    // As wide in any resolution, at least a pixel and a half unless it's meant to be less, and never much of a small model.
    float pixels = max(_Pixels * _ScreenParams.y / 1440.0, min(_Pixels, 1.5));
    float halfLength = HalfLength(v) * abs(UNITY_MATRIX_P._m11) / pos.w * _ScreenParams.y * 0.5;
    pixels = min(pixels, _Most * halfLength);
    pos.xy += way * (pixels * 2.0 / _ScreenParams.xy) * pos.w;
    return pos;
}

#endif
