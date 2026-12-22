// Full-screen triangle. All velocities are periodic in the project's cycle.
cbuffer Controls : register(b0) {
    float4 frame;  // phase, duration, effect, opacity
    float4 style;  // speed, density, sin, cos
    float4 camera; // offset, parallax margin, layer seed
    float4 crop;
};
Texture2D photo : register(t0);
Texture2D stencilMap : register(t1);
SamplerState linearClamp : register(s0);
struct Vertex { float4 pos : SV_Position; float2 uv : TEXCOORD; };
Vertex VS(uint id : SV_VertexID) {
    Vertex v;
    v.uv = float2((id<<1)&2, id&2);
    v.pos = float4(v.uv*float2(2,-2)+float2(-1,1),0,1);
    return v;
}
float hash(float2 p) {
    float3 q = frac(p.xyx * float3(.1031,.1030,.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y)*q.z);
}
float noise(float2 p) {
    float2 i = floor(p), f = frac(p);
    f = f*f*(3-2*f);
    return lerp(lerp(hash(i), hash(i+float2(1,0)), f.x),
                lerp(hash(i+float2(0,1)),hash(i+1),f.x), f.y);
}
float4 PS(Vertex input) : SV_Target {
    float2 uv = (input.uv-.5)*crop.xy+.5;
    float2 src = (uv-.5)*(1-2*camera.z)+.5+camera.xy;
    int effect = (int)frame.z;
    if (effect == 0) return float4(photo.SampleLevel(linearClamp,src,0).rgb,1);
    float a = frame.w * stencilMap.SampleLevel(linearClamp,src,0).r;
    if (a < .002) return 0;
    float density = style.y;
    float cycles = frame.y*style.x;
    float theta = 6.2831853 * frac(frame.x * max(1,round(cycles*.23)));
    float2 p = (uv + camera.xy*1.8) * float2(1.77778,1) + camera.w;
    float2 q = float2(dot(p, float2(style.w,-style.z)), dot(p, style.zw));
    if (effect == 6) { // underwater refraction and narrow crests
        float2 r = float2(dot(src, float2(style.w,-style.z)),dot(src,style.zw));
        float y = r.y*(120+350*density);
        float wave = sin(y+theta*2+sin(r.x*19+theta)*2)
                   + .52*sin(y*1.73-theta*3+r.x*33);
        float2 offset = float2(.002*sin(y+theta),.005*wave);
        float3 water = photo.SampleLevel(linearClamp,src+offset,0).rgb;
        return float4(water + float3(.10,.16,.22)*smoothstep(1.2,1.5,wave),a);
    }
    if (effect == 3) { // fog, drifting along a closed path
        float2 drift = float2(sin(theta),cos(theta)*.36);
        float2 x = q*float2(2.5,5);
        float n = noise(x+drift)*.55+noise(x*2.4-drift)*.3+noise(x*5+drift*2)*.15;
        return float4(.78,.79,.97,a*smoothstep(.58-density*.48,.92,n)*.75);
    }
    // Two depths, random offsets in cells. Vertical travel wraps every 12 cells.
    float light = 0;
    [unroll] for (int j=0; j<2; ++j) {
        float2 grid = q * (j==0 ? 14 : 23);
        if (effect == 1) grid.x *= 2;
        float velocity = effect==1 ? 2.4 : effect==2 ? .19 : effect==5 ? -.09 : 0;
        float turns = max(1,round(abs(velocity)*cycles*(1+j*.45)));
        grid.y -= 12*frac(frame.x*turns)*sign(velocity);
        float2 cell = floor(grid);
        cell.y -= floor(cell.y/12)*12;
        float seed = hash(cell+31*j);
        float2 d = frac(grid)-.5 - (float2(hash(cell+7),hash(cell+17))-.5)*float2(.68,.42);
        float pulse = .55+.45*sin(theta*(1+j)+seed*42);
        if (effect==2 || effect==5) d.x += sin(seed*100+theta)*.105;
        float r = length(d);
        float s = .55+seed*.7;
        float b;
        if (effect==1) b = saturate(1-abs(d.x)*36)*saturate(1-abs(d.y)*4);
        else if (effect==2) b = 1-smoothstep(.014*s,.057*s,r);
        else if (effect==4) b = pulse*(1-smoothstep(.01,.043,r)+.31*exp(-r*18));
        else b = (.46+.54*pulse)*(1-smoothstep(.012,.05*s,r)+.63*exp(-r*13));
        light += b * step(hash(cell+55),density) * (j==0 ? 1 : .65);
    }
    return float4(effect==5 ? float3(1,.77,.37) : float3(.86,.92,1), saturate(light)*a);
}
