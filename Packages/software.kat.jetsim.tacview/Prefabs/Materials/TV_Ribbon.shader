// The trail behind each aircraft, like Tacview's: the last part of its flight, as wide as its wings and banked with them,
// in its side's light colour on top and dark one underneath. It's drawn after the aircraft, and where it's inside its own,
// a little further back. TV_Player draws one small mesh an aircraft, instanced: a row a step along each frame gap the trail
// reaches over, on both edges. Each vertex works out from its index which gap and step it is, reads the frames around the
// gap from a texture of the recording's places and rotations, and works out its step along them: both edges of the
// trail at the aircraft's place, with a normal out to the wing tip. Its tangent is the way it was flown, for how wide one seen edge on is on the screen, and w how far
// that moved a wing tip by turning; see TV_Pixels.cginc for the anti-aliasing.
Shader "KatSoftware/JetSim/Tacview/Ribbon"
{
    Properties
    {
        _Alpha ("Alpha at the aircraft", Range(0, 1)) = 0.95
        _Edge ("Where the light edge underneath starts", Range(0, 1)) = 0.79
        _MinHalfWidth ("Least half width, in table units", Float) = 0.0006
        [HideInInspector] _WidthScale ("How much wider than real", Float) = 1
        [HideInInspector] _HeightScale ("How much the trails' root stretches heights", Float) = 1
        [HideInInspector] _TableView ("What the table shows; see TV_Pixels.cginc", Vector) = (0, 0, 0, 0)
        [HideInInspector] _Frames ("A ring of frames, set by TV_Player", 2D) = "black" {}
        [HideInInspector] _Vehicles ("Per vehicle, set by TV_Player", 2D) = "black" {}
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
        float4x4 _TrailToWorld; // The trails' root, as every instance is drawn where it is.
        float _WidthScale;
        float _HeightScale;
        float _Now;
        float _Length; // Seconds.
        float4x4 _WorldToTable;
        float4 _TableView;
        static const float _NEAR = 0.3; // Seconds behind the aircraft that are all the way back,
        static const float _FAR = 0.8; // and that aren't any more.
        static const float _BACK = 1.3; // Half widths.

        // A ring of frames, frame f in row f % _Ring, with their times: each vehicle's place, then its rotation. It has
        // the frames from _FrameFrom through _FrameTo.
        Texture2D<float4> _Frames;
        float _Times[129]; // TV_Player._RIBBON_RING.
        float _Ring;
        float _FrameFrom;
        float _FrameTo;
        // The gaps the trails reach over: from _FirstGap's frame, _Gaps of them. The mesh has room for _GapSlots, and the
        // rest are the last one's end.
        float _FirstGap;
        float _Gaps;
        float _GapSlots;
        float _Steps; // A frame gap's, TV_Player._RIBBON_STEPS.
        float _VehicleOffset; // The draw call's first vehicle.
        Texture2D<float4> _Vehicles; // Per vehicle: its half span and bottom colour as one number, then its top colour.
        static const float _TELEPORT_SPEED = 1000; // m/s, TV_Player's. A gap faster than this is a respawn, with no trail.

        // Only which vertex it is, and which aircraft's trail.
        struct appdata
        {
            float3 unused : POSITION;
            uint id : SV_VertexID;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // Where a step is, along the same curve as TV_Player.SetPair's, and its wing tip. uv is the time and the bottom colour
        // as one number, negative where the front of the mesh is the bottom. The colour is the top's, with which edge it is
        // in alpha.
        struct Step
        {
            float3 vertex;
            float3 normal;
            float4 tangent;
            float2 uv;
            float4 color;
            bool gone; // Across a respawn.
        };

        // As Quaternion.Slerp: the short way round, and straight across when they're nearly the same.
        float4 Slerp(float4 a, float4 b, float s)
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

        float3 Rotate(float4 q, float3 v)
        {
            float3 t = 2 * cross(q.xyz, v);
            return v + q.w * t + cross(q.xyz, t);
        }

        // A frame's row: the first the ring has again before it, and the last again after it.
        uint Row(float frame)
        {
            return (uint)clamp(frame, _FrameFrom, _FrameTo) % (uint)_Ring;
        }

        float3 Place(uint vehicle, uint row)
        {
            return _Frames.Load(int3(vehicle * 2, row, 0)).xyz;
        }

        // The mesh is an edge's rows, then the other's: a row a step along each gap, then the last gap's end.
        Step RibbonStep(appdata v, uint vehicle)
        {
            uint steps = (uint)_Steps;
            uint half_ = (uint)_GapSlots * steps + 1;
            uint edge = v.id >= half_ ? 1 : 0;
            uint row = v.id - edge * half_;
            uint gap = min(row / steps, (uint)_GapSlots - 1);
            float s = (row - gap * steps) * (1.0 / steps);
            uint gaps = max((uint)_Gaps, 1u);
            if (gap >= gaps)
            {
                gap = gaps - 1;
                s = 1;
            }
            // Its gap's frame and the one after, and the one before and after those: the first again at the start, and
            // the last again past the end.
            float frame = _FirstGap + gap;
            uint rBefore = Row(frame - 1);
            uint r0 = Row(frame);
            uint r1 = Row(frame + 1);
            uint rAfter = Row(frame + 2);
            float t0 = _Times[r0];
            float t1 = _Times[r1];
            float tBefore = _Times[rBefore];
            float tAfter = _Times[rAfter];
            float length_ = t1 - t0;
            float3 p0 = Place(vehicle, r0);
            float3 p1 = Place(vehicle, r1);
            float3 pBefore = Place(vehicle, rBefore);
            float3 pAfter = Place(vehicle, rAfter);
            float4 q0 = _Frames.Load(int3(vehicle * 2 + 1, r0, 0));
            float4 q1 = _Frames.Load(int3(vehicle * 2 + 1, r1, 0));
            float4 own = _Vehicles.Load(int3(vehicle * 2, 0, 0));
            float3 tip = float3(own.x, 0, 0);

            Step o = (Step)0;
            o.color = float4(_Vehicles.Load(int3(vehicle * 2 + 1, 0, 0)).rgb, edge);
            o.gone = false;
            float bottom = own.y;
            float3 right;
            if (all(p0 == p1) && all(p0 == pBefore) && all(p0 == pAfter) && all(q0 == q1))
            {
                // Parked, or a ground unit. Every step is the same place, so it has no size and needs no curve.
                o.vertex = p0;
                o.tangent = 0;
                right = Rotate(q0, tip);
            }
            else
            {
                float3 move = p1 - p0;
                float reach = _TELEPORT_SPEED * length_;
                // Not across a respawn or a teleport, and not bent towards one. The step at the start is the gap before's end.
                o.gone = dot(move, move) > reach * reach && s > 0;
                float reachBefore = _TELEPORT_SPEED * (t0 - tBefore);
                if (dot(p0 - pBefore, p0 - pBefore) > reachBefore * reachBefore) pBefore = p0 - move;
                float reachAfter = _TELEPORT_SPEED * (tAfter - t1);
                if (dot(pAfter - p1, pAfter - p1) > reachAfter * reachAfter) pAfter = p1 + move;

                // TV_Player.CurveBasis's columns: by the powers of s, how much of each of the four frames.
                float a = t1 - tBefore > 0 ? length_ / (t1 - tBefore) : 0;
                float b = tAfter - t0 > 0 ? length_ / (tAfter - t0) : 0;
                float4 c0 = float4(-a, 0, a, 0);
                float4 c1 = float4(2 * a, b - 3, 3 - 2 * a, -b);
                float4 c2 = float4(-a, 2 - b, a - 2, b);
                float4 c3 = float4(0, 1, 0, 0);
                float s2 = s * s;
                float4 w = s * c0 + s2 * c1 + s2 * s * c2 + c3;
                float4 dw = c0 + 2 * s * c1 + 3 * s2 * c2;
                o.vertex = s < 1 ? w.x * pBefore + w.y * p0 + w.z * p1 + w.w * pAfter : p1;
                o.tangent.xyz = dw.x * pBefore + dw.y * p0 + dw.z * p1 + dw.w * pAfter;
                o.tangent.w = distance(Rotate(q1, tip), Rotate(q0, tip));
                right = Rotate(Slerp(q0, q1, s), tip);
                // Flying backwards, the front of the mesh is the bottom.
                if (dot(Rotate(q0, float3(0, 0, 1)), move) < -0.5) bottom = -bottom;
            }
            o.normal = edge ? right : -right;
            o.uv = float2(t0 + length_ * s, bottom);
            return o;
        }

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

        v2f vert(appdata input)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            uint vehicle = (uint)_VehicleOffset;
            #ifdef UNITY_INSTANCING_ENABLED
            vehicle += unity_InstanceID;
            #endif
            Step v = RibbonStep(input, vehicle);
            // The instances' own matrices are all the identity. Reading them keeps Unity's per-instance buffer in the
            // shader, or DrawMeshInstanced draws none of them.
            float4x4 toWorld = mul(UNITY_MATRIX_M, _TrailToWorld);

            v.normal *= _WidthScale;
            v.normal.y /= max(_HeightScale, 1e-6); // The root stretches where it is, but not how wide it is.
            // Turning more than it flies, as when taxiing round, its wing tips would sweep a fan over itself, so it narrows to a line.
            float flown = length(v.tangent.xyz);
            if (v.tangent.w > 0) v.normal *= saturate(2 - 2 * v.tangent.w / max(flown, 1e-6));
            float halfWidth = length(v.normal);
            float widened = max(halfWidth, _MinHalfWidth / max(_MapScale, 1e-9));
            float3 local = v.vertex + v.normal * (widened / max(halfWidth, 1e-6));
            float4 world = mul(toWorld, float4(local, 1));
            o.pos = UnityWorldToClipPos(world.xyz);

            // Half its width on the screen, straight across the way it goes there. It's grown to a pixel, and by the
            // pixel around it. Along the way it goes, the edge stays where it is. One that turns more than it flies, such
            // as in a spin, has edges that go some other way, so it only gets the pixel around it, along its wings.
            float4 middle = UnityWorldToClipPos(mul(toWorld, float4(v.vertex, 1)).xyz);
            float edge = v.color.a * 2 - 1;
            o.across = float3(edge * 2, 1, 1);
            o.cover = 1;
            if (min(middle.w, o.pos.w) > 1e-3)
            {
                float2 perNdc = PixelsPerNdc();
                float2 middlePixels = middle.xy / middle.w * perNdc;
                float2 out_ = o.pos.xy / o.pos.w * perNdc - middlePixels;
                float4 ahead = mul(UNITY_MATRIX_VP, float4(mul((float3x3)toWorld, v.tangent.xyz), 0));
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
            float back = _BACK * saturate((_FAR - (_Now - v.uv.x)) / (_FAR - _NEAR)) * length(mul((float3x3)toWorld, v.normal));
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
            // Not a number, so the triangles across a respawn aren't drawn.
            if (v.gone) o.pos = asfloat(0x7fc00000);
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
            #pragma target 3.5 // For SV_VertexID.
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
            #pragma target 3.5 // For SV_VertexID.
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            ENDCG
        }
    }
}
