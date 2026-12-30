// The pieces of the weather, one kind after the other: where each one is, and what it looks like. Only for SimpleMovementsWeather.shader.
//
// Two rules hold for all of them:
// - A piece is never thinner than about a pixel. Where it would be, it is drawn that thin and fainter instead, so far rain is a fine
//   veil and does not flicker.
// - Close to the camera, and at the sides of the box where pieces come in and go out, they fade.

#define SMW_RAIN 0       // drops, grains of sand: streaks along the way they fly
#define SMW_SPLASH 1     // where drops hit: a little crown on the ground, rings on water
#define SMW_SNOW 2
#define SMW_HAIL 3       // falls, bounces twice, lies there for a moment
#define SMW_CURTAIN 4    // far away: a whole patch of streaks or flakes on one square
#define SMW_CLOUD 5      // sand, dust, mist, snow whirled up
#define SMW_LEAF 6
#define SMW_STREAM 7     // sand or snow running along the ground
#define SMW_BOLT 8
#define SMW_FUNNEL 9
#define SMW_WHIRL 10     // leaves and boards round the foot of a tornado
#define SMW_SKIRT 11     // dust round its foot
#define SMW_BIT 12       // on the characters: breath, drips, what their feet throw up

struct Attributes
{
    float3 seed : POSITION;      // a random place in the box (0-1); lightning: a point of it; the funnel: around, up, which layer; bits: where
    float4 corner : TEXCOORD0;   // corner of the square (-1 or 1), which one of all it is (0-1; bits: how large), a random number
    float3 along : TEXCOORD1;    // lightning: the way it goes on; bits: how much shows, drop (0), breath (1) or powder (2), how long it is
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float4 uv : TEXCOORD0;       // place on the square (-1 to 1), a random number, more by kind
    half4 color : TEXCOORD1;     // with the light in it, and how much shows
    float4 world : TEXCOORD2;    // w: metres in front of the camera
    half fog : TEXCOORD3;
    UNITY_VERTEX_OUTPUT_STEREO
};

struct Piece
{
    float3 at;                   // this corner of it, in the world
    float2 uv;
    float own;
    float shows;
    half3 color;
};

float Pixel(float far) { return far * 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y); }

float3 InBox(float3 seed, float faster) { return _BoxMin.xyz + _Box.xyz * frac(seed + _Phase.xyz + faster * _Extra.xyz); }

float Edge(float3 p)
{
    float3 off = abs((p - _BoxMin.xyz) / _Box.xyz * 2.0 - 1.0);
    return saturate((1.0 - max(off.x, max(off.y, off.z))) * _Fade.z);
}

float EdgeFlat(float2 xz)
{
    float2 off = abs((xz - _BoxMin.xz) / _Box.xz * 2.0 - 1.0);
    return saturate((1.0 - max(off.x, off.y)) * _Fade.z);
}

float Near(float far) { return smoothstep(_Fade.x, _Fade.y, far); }

// ------------------------------------------------------------------ rain, grains of sand

void Rain(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, faster = floor(r * 4.0);
    float3 p = InBox(seed, faster);
    if (_Velocity.w > 0.0)       // sand does not fly straight
        p += float3(0.0, sin(_Phase.w * 5.0 + r * 60.0) + 0.6 * sin(_Phase.w * 8.7 + r * 91.0), 0.0) * _Velocity.w;
    float3 to = p - eye;
    float far = length(to);

    // The streak is the way it crosses the picture while the camera's shutter is open: it leans towards someone who runs.
    float3 crosses = _Velocity.xyz * (1.0 + 0.125 * faster) - _Passing.xyz;
    float speed = max(length(crosses), 0.01), reach = speed * _Size.y * (0.7 + 0.6 * frac(r * 13.7));
    float3 along = crosses / speed;
    float ground = SMW_Cover(p.xz).x;
    o.shows = Near(far) * Edge(p) * step(ground, p.y + 0.5 * reach * abs(along.y));

    // Its lower end stops on the ground.
    float3 at = p + along * (0.5 * reach * corner.y);
    at -= along * min(reach, max(0.0, ground - at.y) / max(-along.y, 0.05));

    float wide = max(_Size.x, Pixel(far) * _Size.z);
    float3 side = cross(along, to);
    o.at = at + side * (corner.x * 0.5 * wide / max(length(side), 1e-4));
    o.shows *= _Size.x / wide * (0.6 + 0.4 * frac(r * 7.1));
}

// ------------------------------------------------------------------ where drops hit

void Splash(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, clock = _Phase.w / (_Size.y * (0.75 + 0.5 * frac(r * 5.1))) + r * 7.0;
    float turn = floor(clock), age = clock - turn;
    float2 at = _BoxMin.xz + _Box.xz * frac(seed.xz + frac(turn * float2(0.7548777, 0.5698403)) + _Phase.xz);
    float2 cover = SMW_CoverSmooth(at);
    float3 p = float3(at.x, cover.x, at.y);
    float far = distance(p, eye);
    bool water = cover.y > 0.5;
    float size = _Size.x * (0.6 + 0.8 * frac(r * 9.7 + turn * 0.37)) * (water ? 2.6 : 1.0);
    float drawn = max(size, Pixel(far) * _Size.z);
    if (water)
        p += float3(corner.x, 0.0, corner.y) * drawn + float3(0.0, 0.015, 0.0);
    else
        p += UNITY_MATRIX_V[0].xyz * (corner.x * drawn) + float3(0.0, (corner.y * 0.5 + 0.42) * drawn * 1.3, 0.0);
    o.at = p;
    o.own = age + (water ? 2.0 : 0.0);
    o.shows = Near(far) * EdgeFlat(at) * step(-0.5, cover.y) * (size / drawn) * (size / drawn);
}

// ------------------------------------------------------------------ snow

void Snow(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, faster = floor(r * 4.0), t = _Phase.w;
    float3 p = InBox(seed, faster);
    p += float3(sin(t * 1.1 + r * 40.0), 0.35 * sin(t * 1.7 + r * 60.0), cos(t * 0.9 + r * 50.0)) * _Size.w;
    float3 to = p - eye;
    float far = length(to), radius = _Size.x * (0.55 + 0.9 * frac(r * 6.3));
    float drawn = max(radius, Pixel(far) * _Size.z);
    float ground = SMW_Cover(p.xz).x;
    o.shows = Near(far) * Edge(p) * saturate((p.y - ground) * 8.0) * (radius / drawn) * (radius / drawn);

    // In a storm the flakes are streaks, in still air they are round.
    float3 crosses = _Velocity.xyz * (1.0 + 0.125 * faster) - _Passing.xyz;
    float3 back = to / max(far, 1e-4), flat = crosses - back * dot(crosses, back);
    float speed = length(flat), longer = clamp(speed * _Size.y / (2.0 * drawn), 1.0, 14.0);
    float3 up = speed > 0.01 ? flat / speed : UNITY_MATRIX_V[1].xyz;
    up = normalize(lerp(UNITY_MATRIX_V[1].xyz, up, saturate(longer - 1.0)) + 1e-4);
    float3 side = normalize(cross(up, back));
    o.at = p + (side * corner.x + up * (corner.y * longer)) * drawn;
    o.shows /= sqrt(longer);
    o.own = saturate(radius / (Pixel(far) * 6.0)) * saturate(2.0 - longer); // how much of its star can be seen
}

// ------------------------------------------------------------------ hail

void Hail(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, fall = _Size.y, drop = _Size.w / fall;
    float first = 0.36 + 0.3 * frac(r * 3.7), second = first * 0.5, rest = 1.2 + 3.0 * frac(r * 5.3);
    float cycle = drop + first + second + rest, clock = _Phase.w / cycle + r * 11.0, turn = floor(clock), t = (clock - turn) * cycle;
    float2 at = _BoxMin.xz + _Box.xz * frac(seed.xz + frac(turn * float2(0.7548777, 0.5698403)) + _Phase.xz);
    float2 cover = SMW_CoverSmooth(at), way;
    sincos(r * 40.0 + turn, way.x, way.y);
    float radius = _Size.x * (0.6 + 0.8 * frac(r * 8.9));
    bool known = cover.y > -0.5;
    float ground = known ? cover.x : _BoxMin.y;
    float3 p = float3(at.x, ground + radius, at.y), moves = float3(0.0, 0.0, 0.0);
    float there = 1.0;
    if (t < drop)
    {
        float3 flies = float3(_Velocity.x, -fall, _Velocity.z);
        p -= flies * (drop - t);
        moves = flies - _Passing.xyz;
        there = saturate(t * 6.0);
    }
    else
    {
        // On to where it landed: on water and in the unknown it is gone, elsewhere it jumps up twice (falling back takes as long).
        there = known && cover.y < 0.5 ? 1.0 : 0.0;
        t -= drop;
        float b = t < first ? t : min(t - first, second), length1 = t < first ? first : second;
        float2 on = way * (0.9 * min(t, first) + 0.5 * clamp(t - first, 0.0, second));
        float2 here = SMW_CoverSmooth(at + on);
        p.xz += on;
        p.y = max(ground, abs(here.x - ground) < 1.2 ? here.x : ground) + radius * 0.7 + 4.9 * b * (length1 - b);
        there *= saturate((cycle - drop - t) * 1.5);       // melts away
    }
    float3 to = p - eye;
    float far = length(to), drawn = max(radius, Pixel(far) * _Size.z);
    float3 back = to / max(far, 1e-4), flat = moves - back * dot(moves, back);
    float speed = length(flat), longer = clamp(speed * 0.02 / (2.0 * drawn), 1.0, 7.0);
    float3 up = longer > 1.01 ? flat / speed : UNITY_MATRIX_V[1].xyz, side = normalize(cross(up, back) + 1e-5);
    o.at = p + (side * corner.x + up * (corner.y * longer)) * drawn;
    o.shows = there * Near(far) * EdgeFlat(at) * step(ground, p.y + 0.5) * (radius / drawn) * (radius / drawn) / sqrt(longer);
}

// ------------------------------------------------------------------ patches of far rain or snow

void Curtain(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, faster = floor(r * 4.0);
    float3 p = InBox(seed, faster), to = p - eye;
    float far = max(length(to.xz), 0.1);
    float2 size = _Size.xy * (0.4 + 0.2 * frac(r * 4.3));
    float ground = SMW_Cover(p.xz).x;
    // Upright, turned to the camera, and leaning with the wind.
    float up = corner.y * size.y;
    float2 lean = clamp(_Velocity.xz / max(-_Velocity.y, 0.5), -1.6, 1.6);
    o.at = p + float3(to.z, 0.0, -to.x) / far * (corner.x * size.x) + float3(-lean.x * up, up, -lean.y * up);
    o.uv = corner.xy;
    o.shows = Near(far) * Edge(p) * step(ground, p.y + 1.0);
}

// ------------------------------------------------------------------ clouds of sand, mist, whirled up snow

void Cloud(float3 p, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, radius = _Size.x * (0.65 + 0.7 * frac(r * 3.9)), high = radius * _Size.y;
    if (_Size.w > 0.5)
    {
        p.y = SMW_CoverSmooth(p.xz).x + high * (0.25 + 0.5 * frac(r * 23.0));
    }
    float3 to = p - eye;
    float far = length(to);
    float3 right = UNITY_MATRIX_V[0].xyz, up = _Size.w > 0.5 ? float3(0.0, 1.0, 0.0) : UNITY_MATRIX_V[1].xyz;
    float2 c = corner.xy;
    if (_Size.w < 0.5)                    // up in the air each one is turned its own way
    {
        float s, k;
        sincos(r * 6.2831853 + _Phase.w * 0.12 * (frac(r * 31.0) - 0.5), s, k);
        c = float2(c.x * k - c.y * s, c.x * s + c.y * k);
    }
    o.at = p + right * (c.x * radius) + up * (c.y * high);
    // One that the camera is inside of would cover everything.
    o.shows = o.shows * Near(far) * smoothstep(0.25, 1.1, far / radius);
}

// ------------------------------------------------------------------ leaves

void Leaf(float3 p, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, t = _Phase.w;
    float ground = SMW_Cover(p.xz).x;
    p.y = max(p.y, ground + 0.03);
    float far = distance(p, eye), size = _Size.x * (0.6 + 0.8 * frac(r * 8.7)), drawn = max(size, Pixel(far) * _Size.z);
    // It tumbles around an axis of its own.
    float3 axis = normalize(float3(frac(r * 17.0), frac(r * 29.0), frac(r * 41.0)) - 0.5 + 1e-3), other = normalize(cross(axis, float3(0.31, 0.9, 0.29)));
    float3 third = cross(axis, other);
    float s, c;
    sincos(t * (3.0 + 6.0 * frac(r * 13.0)) + r * 90.0, s, c);
    float3 face = other * c + third * s;
    o.at = p + (axis * corner.y + face * corner.x) * drawn;
    o.own = frac(r * 53.0);
    o.color = lerp(_ColorA.rgb, _ColorB.rgb, (half)o.own) * (half)(0.65 + 0.35 * abs(s) + 0.25 * frac(r * 61.0));
    o.shows = o.shows * Near(far) * (size / drawn) * step(ground, p.y + 0.1);
}

// ------------------------------------------------------------------ sand and snow running along the ground

void Stream(float3 seed, float4 corner, float3 eye, inout Piece o)
{
    float r = corner.w, faster = floor(r * 4.0);
    float3 p = InBox(seed, faster);
    float2 to = _Velocity.xz / max(length(_Velocity.xz), 0.01), side = float2(-to.y, to.x);
    float size = 0.6 + 0.8 * frac(r * 3.3);
    float2 at = p.xz + to * (corner.y * 0.5 * _Size.x * size) + side * (corner.x * 0.5 * _Size.y * size + 0.25 * sin(_Phase.w * 1.7 + r * 50.0 + corner.y));
    float2 middle = SMW_CoverSmooth(p.xz), here = SMW_CoverSmooth(at);
    float step1 = abs(here.x - middle.x);
    o.at = float3(at.x, (step1 < 2.0 ? here.x : middle.x) + _Size.w * (1.0 + 0.6 * corner.y), at.y);
    o.shows = Near(distance(float3(p.x, middle.x, p.z), eye)) * EdgeFlat(p.xz) * step(-0.5, middle.y) * step(middle.y, 0.5) * step(-0.5, here.y);
}

// ------------------------------------------------------------------ lightning, tornado

void Bolt(float3 seed, float4 corner, float3 along, float3 eye, inout Piece o)
{
    float3 p = _BoxMin.xyz + seed, to = p - eye;
    float far = length(to), wide = max(corner.z, Pixel(far) * 1.2);
    float3 side = cross(along, to);
    o.at = p + side * (corner.x * wide / max(length(side), 1e-4));
    o.shows = corner.w * _Box.w;
    o.own = corner.y;
}

void Bit(float3 seed, float4 corner, float3 how, float3 eye, inout Piece o)
{
    float3 p = _BoxMin.xyz + seed;
    float far = distance(p, eye), drawn = max(corner.z, Pixel(far) * 0.7);
    o.at = p + UNITY_MATRIX_V[0].xyz * (corner.x * drawn) + UNITY_MATRIX_V[1].xyz * (corner.y * drawn * how.z);
    o.shows = how.x * Near(far) * (corner.z / drawn);
    o.own = how.y;
    o.color = how.y < 0.5 ? _ColorB.rgb : how.y < 1.5 ? _ColorA.rgb : (half3)_Extra.rgb;
}

// The middle of the funnel at a height (0-1), which snakes, and how wide it is there.
float4 Funnel(float up)
{
    float t = _Phase.w;
    float2 snake = float2(sin(up * 5.1 + t * 0.7) + 0.5 * sin(up * 11.0 - t * 1.1), cos(up * 4.3 - t * 0.55) + 0.5 * cos(up * 9.0 + t * 0.9));
    float2 off = _Velocity.xz * up * up + snake * (_Box.z * 0.03 * up * (1.3 - up));
    return float4(_BoxMin.x + off.x, _BoxMin.y + up * _Box.z, _BoxMin.z + off.y, lerp(_Box.x, _Box.y, pow(up, 1.7)) * (1.0 + 0.1 * sin(up * 23.0 - t * 3.0)));
}

void FunnelWall(float3 seed, float3 eye, inout Piece o)
{
    float4 middle = Funnel(seed.y);
    float s, c;
    sincos(seed.x * 6.2831853, s, c);
    float3 out1 = float3(c, 0.0, s);
    o.at = middle.xyz + out1 * (middle.w * (1.0 - 0.27 * seed.z));
    o.uv = seed.xy;
    // The wall is thickest where one looks along it: thin in the middle, and gone at the very edge.
    float3 to = normalize(o.at - eye);
    o.own = abs(dot(out1, to));
    o.shows = smoothstep(0.0, 0.04, seed.y + 0.02) * (1.0 - smoothstep(0.78, 1.0, seed.y)) * _Box.w;
}

// Round the foot of the funnel: everything it has picked up.
float3 Whirl(float3 seed, float r, inout Piece o)
{
    float up = frac(seed.y + _Phase.w * (0.05 + 0.09 * frac(r * 7.0))), near = seed.z * seed.z;
    float4 middle = Funnel(up * _Size.w);
    float reach = middle.w + _Box.x * (0.4 + 3.2 * near), turn = seed.x * 6.2831853 + _Phase.w * _Velocity.w / (0.6 + 1.6 * near), s, c;
    sincos(turn, s, c);
    o.shows = saturate(up * 8.0) * saturate((1.0 - up) * 4.0);
    return middle.xyz + float3(c * reach, 0.0, s * reach);
}

// ------------------------------------------------------------------ all of them

Varyings WeatherVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = float4(2.0, 2.0, 2.0, 1.0); // beside the picture: not drawn

    int kind = (int)(_BoxMin.w + 0.5);
    float r = input.corner.w;
    float3 eye = GetCameraPositionWS();
    Piece o = (Piece)0;
    o.uv = input.corner.xy;
    o.color = _ColorA.rgb;
    o.shows = 1.0;
    float there = kind == SMW_BOLT || kind == SMW_FUNNEL || kind == SMW_BIT ? 1.0 : saturate((1.0 - input.corner.z / max(_Box.w, 1e-6)) * 20.0);
    [branch] if (there > 0.0)
    {
        [branch] if (kind == SMW_RAIN) Rain(input.seed, input.corner, eye, o);
        else if (kind == SMW_SPLASH) Splash(input.seed, input.corner, eye, o);
        else if (kind == SMW_SNOW) Snow(input.seed, input.corner, eye, o);
        else if (kind == SMW_HAIL) Hail(input.seed, input.corner, eye, o);
        else if (kind == SMW_CURTAIN) Curtain(input.seed, input.corner, eye, o);
        else if (kind == SMW_CLOUD)
        {
            float3 p = InBox(input.seed, floor(r * 4.0));
            float2 ground = SMW_Cover(p.xz);
            o.shows = _Size.w > 0.5 ? EdgeFlat(p.xz) * step(-0.5, ground.y) : Edge(p) * saturate((p.y - ground.x) / _Size.x + 0.5);
            Cloud(p, input.corner, eye, o);
        }
        else if (kind == SMW_LEAF)
        {
            float3 p = InBox(input.seed, floor(r * 4.0));
            float t = _Phase.w * (0.8 + 0.7 * frac(r * 3.0)) + r * 70.0;
            o.shows = Edge(p);
            Leaf(p + float3(sin(t), 0.6 * sin(t * 1.7 + 1.0), cos(t * 0.8)) * _Velocity.w, input.corner, eye, o);
        }
        else if (kind == SMW_STREAM) Stream(input.seed, input.corner, eye, o);
        else if (kind == SMW_BOLT) Bolt(input.seed, input.corner, input.along, eye, o);
        else if (kind == SMW_FUNNEL) FunnelWall(input.seed, eye, o);
        else if (kind == SMW_BIT) Bit(input.seed, input.corner, input.along, eye, o);
        else if (kind == SMW_WHIRL) Leaf(Whirl(input.seed, r, o), input.corner, eye, o);
        else Cloud(Whirl(input.seed, r, o), input.corner, eye, o);

        o.shows *= there * _ColorA.a;
        [branch] if (o.shows > 0.002)
        {
            output.positionCS = TransformWorldToHClip(o.at);
            output.uv = float4(o.uv, r, o.own);
            output.color = half4(o.color, (half)o.shows);
            output.world = float4(o.at, -mul(UNITY_MATRIX_V, float4(o.at, 1.0)).z);
            output.fog = (half)ComputeFogFactor(output.positionCS.z);
        }
    }
    return output;
}

// A drop bursts: a short column in the middle, beads thrown out to all sides, and a thin sheet of water around them.
half Crown(float2 uv, float r, float age)
{
    float sum = 0.0;
    [unroll]
    for (int i = 0; i < 6; i++)
    {
        float own = frac(r * 37.0 + i * 0.618034), side = (i - 2.5) * 0.36 + (own - 0.5) * 0.3;
        float2 bead = float2(side * (0.15 + 0.85 * sqrt(age)), -0.8 + (1.5 + 2.6 * own * (1.0 - abs(side))) * age * (1.0 - age) * 2.2);
        float2 off = (uv - bead) * float2(1.0, 0.75);
        sum += smoothstep(0.13, 0.03, length(off));
    }
    sum += 0.8 * smoothstep(0.1, 0.0, abs(uv.x)) * step(uv.y, -0.75 + 1.5 * age * (1.0 - age) * 2.0) * (1.0 - age);
    float2 low = float2(uv.x, (uv.y + 0.82) * 4.5);
    sum += 0.55 * smoothstep(0.9, 0.1, length(low) / (0.25 + 0.7 * age)) * (1.0 - age);
    return (half)(saturate(sum) * (1.0 - age * age));
}

half Rings(float2 uv, float age)
{
    float d = length(uv), a = smoothstep(0.13, 0.0, abs(d - (0.12 + 0.82 * age))), b = smoothstep(0.1, 0.0, abs(d - 0.55 * age)) * 0.6;
    return (half)((a + b) * (1.0 - age) * (1.0 - age));
}

// The noise at a place that changes with uv times scale.
#define SMW_NOISE(at, scale) SAMPLE_TEXTURE2D_GRAD(_SMWeatherNoise, sampler_SMWeatherNoise, at, dx * (scale), dy * (scale))

half4 WeatherFragment(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    int kind = (int)(_BoxMin.w + 0.5);
    float2 uv = input.uv.xy, dx = ddx(uv), dy = ddy(uv); // before any branch
    half shows = input.color.a, solid = 1.0; // solid: 1 covers what is behind it, 0 only adds light
    half3 color = input.color.rgb;

    [branch] if (kind == SMW_RAIN)
    {
        half across = (half)(1.0 - uv.x * uv.x);
        shows *= across * (half)(saturate(1.0 - abs(uv.y)) * (0.75 + 0.25 * uv.y) * 1.6);
        solid = 0.7;
    }
    else if (kind == SMW_SPLASH)
    {
        bool water = input.uv.w > 1.5;
        shows *= water ? Rings(uv, input.uv.w - 2.0) : Crown(uv, input.uv.z, input.uv.w);
        solid = 0.6;
    }
    else if (kind == SMW_SNOW)
    {
        float d = length(uv), turn = atan2(uv.y, uv.x + 1e-5) + input.uv.z * 6.2831853;
        float star = lerp(1.0, 0.62 + 0.38 * abs(cos(turn * 3.0)), input.uv.w);
        shows *= (half)smoothstep(1.0, 0.25, d / star);
    }
    else if (kind == SMW_HAIL)
    {
        float d2 = dot(uv, uv);
        shows *= (half)smoothstep(1.0, 0.8, d2);
        half up = (half)(uv.y * 0.5 + 0.5), shine = (half)smoothstep(0.35, 0.05, length(uv - float2(-0.3, 0.38)));
        color = color * (0.55h + 0.5h * up) + input.color.rgb * (0.7h * shine);
    }
    else if (kind == SMW_CURTAIN)
    {
        float2 tiles = 0.5 * _Size.xy / _Size.z;
        half4 there = SMW_NOISE(uv * tiles + float2(input.uv.z * 7.3, input.uv.z * 3.1), tiles);
        half2 end = (half2)saturate((1.0 - abs(uv)) * float2(2.0, 1.6));
        shows *= (_Size.w < 0.5 ? there.r : there.g) * end.x * end.y;
        solid = _Size.w < 0.5 ? 0.7 : 1.0;
    }
    else if (kind == SMW_LEAF || kind == SMW_WHIRL)
    {
        float wide = 0.62 * (1.0 - uv.y * uv.y) * (1.0 - 0.25 * uv.y);
        shows *= (half)smoothstep(0.0, 0.12, wide - abs(uv.x));
        color *= (half)(1.0 - 0.35 * smoothstep(0.1, 0.02, abs(uv.x)));
    }
    else if (kind == SMW_CLOUD || kind == SMW_SKIRT)
    {
        float2 at = uv * _Size.z + float2(input.uv.z * 13.0, input.uv.z * 29.0);
        float drift = _Phase.w * 0.02;
        half a = SMW_NOISE(at + float2(drift, -drift * 0.4), _Size.z).b;
        half b = SMW_NOISE(at * 2.7 - float2(drift * 1.7, drift), _Size.z * 2.7).a;
        half thick = a * 0.65h + b * 0.35h, round = (half)saturate(1.0 - dot(uv, uv));
        shows *= round * (half)smoothstep(0.3, 0.72, thick + 0.22 * round) * (half)SMW_Soft(input.positionCS, input.world.xyz, input.world.w, _Fade.w);
        color = lerp(_ColorB.rgb, color, saturate(thick * 1.7h - 0.25h + 0.25h * (half)uv.y));
    }
    else if (kind == SMW_STREAM)
    {
        float2 tiles = float2(_Size.x * 0.5, _Size.y * 1.6) / _Size.z, at = uv.yx * tiles + float2(input.uv.z * 11.0 - _Phase.w * 0.15, input.uv.z * 5.0);
        half n = SAMPLE_TEXTURE2D_GRAD(_SMWeatherNoise, sampler_SMWeatherNoise, at, dx.yx * tiles, dy.yx * tiles).a;
        shows *= (half)(saturate(1.0 - uv.x * uv.x) * saturate((1.0 - abs(uv.y)) * 1.7)) * smoothstep(0.38h, 0.75h, n);
    }
    else if (kind == SMW_BOLT)
    {
        // A white, thin core in a wide blue glow.
        half d = (half)abs(uv.x), glow = (1.0h - d) * (1.0h - d);
        half core = smoothstep(0.16h, 0.06h, d);
        color = _ColorA.rgb * core * 6.0h + _ColorB.rgb * glow * glow;
        shows = saturate(shows);
        return half4(color * shows, 0.0h);
    }
    else if (kind == SMW_BIT)
    {
        half round = (half)saturate(1.0 - dot(uv, uv));
        float2 at = uv * 0.13 + float2(input.uv.z * 13.0, input.uv.z * 29.0);
        half a = SMW_NOISE(at, 0.13).b, b = SMW_NOISE(at * 2.9, 0.377).a;
        if (input.uv.w < 0.5)
        {
            shows *= saturate(round * 1.6h) * (0.75h + 0.25h * (half)uv.y);
            solid = 0.6;
        }
        else
            shows *= round * smoothstep(0.25h, 0.75h, a * 0.6h + b * 0.4h + 0.28h * round) * (half)SMW_Soft(input.positionCS, input.world.xyz, input.world.w, _Fade.w);
    }
    else // the funnel of a tornado
    {
        float t = _Phase.w, turn = uv.x, up = uv.y;
        half a = SMW_NOISE(float2(turn * 2.0 + up * 1.3 - t * _Velocity.w, up * 1.1 - t * 0.22), float2(2.0, 1.1)).b;
        half b = SMW_NOISE(float2(turn * 5.0 + up * 2.7 - t * _Velocity.w * 1.9, up * 3.4 - t * 0.5), float2(5.0, 3.4)).a;
        half thick = a * 0.6h + b * 0.4h, along = (half)input.uv.w;
        shows *= smoothstep(0.0h, 0.55h, along) * smoothstep(0.22h, 0.6h, thick + 0.18h * (1.0h - (half)up));
        color = lerp(_ColorB.rgb, color, saturate(thick * 1.8h - 0.35h));
    }

    shows = saturate(shows);
    color = MixFog(color, input.fog);
    return half4(color * shows, shows * solid);
}
