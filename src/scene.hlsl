// Full-screen triangle. All velocities are periodic in the project's cycle.
cbuffer Controls : register(b0) {
    float4 frame;  // phase, duration, effect, opacity
    float4 style;  // speed, density, sin, cos
    float4 camera; // offset, parallax margin, layer seed
    float4 crop; // scale XY, offset ZW
    float4 tint;
    float4 tone;
    float4 shift;
    float4 mouse;
    float4 widget;
    float4 sunTop,sunBase,horizon,peaks,nearGrid,farGrid,climate;
    float4 media;
    float4 spectrum[7];

};
Texture2D photo : register(t0);
Texture2D stencilMap : register(t1);
Texture2D sceneTex : register(t2);
Texture2D selection : register(t3);
Texture2D caption : register(t4);
Texture2D badge : register(t5);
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
float3 sunset(float2 uv) {
    float2 p = (uv-float2(.5,.62))*float2(1.77778,1);
    float2 sun = p+float2(0,.30);
    float radius = length(sun);
    float3 sky = lerp(float3(.012,.017,.067),horizon.rgb,.92*exp(-abs(p.y)*7.3));
    sky += sunBase.rgb * (.88*climate.y*exp(-max(0,radius-.225)*17));
    float2 st = p*108;
    float r = hash(floor(st));
    float2 off = frac(st)-.18-.64*float2(r,hash(floor(st)+13));
    sky += climate.z*step(.968,r)*(.74+.26*sin(6.283185*frame.x*4+r*53))*
        (1-smoothstep(.018,.105,length(off)));
    float cut = sun.y+.023;
    float band = saturate((1-cut*3.14-frac(cut*29))*25);
    float stripes = climate.w>.5 && cut>0 ? band : 1;
    float3 disc = lerp(sunTop.rgb,sunBase.rgb,smoothstep(-.22,.115,sun.y));
    sky = lerp(sky,disc,(1-smoothstep(.237,.240,radius))*stripes);

    // Perspective grid. Offset distant vertices vertically on either side of the pass.
    float edge = smoothstep(.09,.83,abs(p.x));
    float rough = noise(float2(p.x*12,1+sin(frame.x*6.283185)))+.4*noise(float2(p.x*29,7));
    float ridge = edge*climate.x*(.08+.19*rough);
    float d = p.y+ridge;
    float ground = smoothstep(-.002,.002,d);
    float z = .6/max(.045,p.y+ridge*.84+.046);
    float2 q = float2(p.x*z*3.6,z*1.36+frame.x*24);
    float2 delta = abs(frac(q-.5)-.5)/max(float2(.0001,.0001),fwidth(q));
    float wire = 1-smoothstep(.42,1.48,min(delta.x,delta.y));
    float diagonal = abs(frac(q.x+q.y-.5)-.5)/max(.0001,fwidth(q.x+q.y));
    float hill = saturate(ridge*6.2-p.y*2);
    float3 ink = lerp(farGrid.rgb,nearGrid.rgb,saturate(p.y*3.1));
    ink=lerp(ink,peaks.rgb,hill);
    float face = hash(float2(floor(q.x)*1.3,floor(q.y)));
    float3 land = float3(.036,.012,.075)+ink*(.038+hill*.23*face+.74*wire+.34*hill*(1-smoothstep(.25,1,diagonal)));
    land=lerp(land,horizon.rgb,.61*exp(-4*max(0,p.y)-abs(p.x)*7));
    land+=peaks.rgb*exp(-abs(d)*180)*edge;
    return lerp(sky,land,ground);
}

float4 finish(float2 uv) {
    float3 base=sceneTex.SampleLevel(linearClamp,uv,0).rgb;
    float3 rgb=base;
    if (tone.w>0) {
        float2 stepUV=tone.w*float2(.005,.009);
        [unroll] for(int i=0;i<8;++i){
            float a=.78539816*i;
            rgb+=sceneTex.SampleLevel(linearClamp,uv+stepUV*float2(cos(a),sin(a)),0).rgb;
        }
        rgb/=9;
    }
    rgb=(rgb-.5)*tone.y+.5+tone.x;
    rgb+=shift.x*float3(.17,.035,-.17);
    rgb=lerp(dot(rgb,float3(.2126,.7152,.0722)).xxx,rgb,tone.z);
    const float3 axis=float3(.5773503,.5773503,.5773503);
    rgb=rgb*shift.z+cross(axis,rgb)*shift.y+axis*dot(axis,rgb)*(1-shift.z);
    if (shift.w==1) rgb=dot(rgb,float3(.2126,.7152,.0722)).xxx;
    if (shift.w==2) rgb=rgb*float3(1.12,.94,.78)+float3(.05,.01,0);
    if (shift.w==3) rgb=rgb*float3(.78,.95,1.14)+float3(0,.012,.05);
    if (shift.w==4) rgb=rgb*float3(1.08,.73,1.22)+float3(.06,0,.06);
    if (widget.w>.5) rgb=lerp(base,rgb,selection.SampleLevel(linearClamp,uv,0).r);
    float2 q=(uv-mouse.xy)*float2(1.77778,1);
    if (mouse.z>.5) rgb+=float3(.35,.24,.56)*exp(-dot(q,q)*75);
    if (mouse.w>.5 && uv.y>.74 && uv.y<=.93) {
        float column=abs(uv.x-.5)*90;
        float height=.93-uv.y;
        if (column<26 && abs(frac(column)-.5)<.38) {
            uint bar=min(25u,(uint)column);
            float amplitude=.185*spectrum[bar/4][bar%4];
            if (height<amplitude) {
                float3 ink=lerp(float3(.51,.23,.94),float3(1,.37,.78),height/.185);
                rgb=rgb*.38+ink*.88;
            }
        }
    }
    if (widget.x>0) {
        float2 cell=(uv-float2(.5,widget.y))*float2(1,1.6875)/widget.x+.5;
        if (all(cell>=0) && all(cell<=1)){
            float4 ink=caption.SampleLevel(linearClamp,cell,0);
            rgb=rgb*(1-ink.a)+ink.rgb;
        }
    }
    if (widget.z>0) {
        float2 cell=(uv-float2(.84,.81))*float2(widget.z*1.77778,1)/media.w+.5;
        if(all(cell>=0)&&all(cell<=1)){
            float4 ink=badge.SampleLevel(linearClamp,cell,0);
            rgb=rgb*(1-ink.a)+ink.rgb;
        }
    }
    return float4(rgb,1);
}

float4 colorize(float3 rgb,float a) {return float4(lerp(rgb,tint.rgb,tint.a),a);}
float4 PS(Vertex input) : SV_Target {
    if(frame.z==9) return finish(input.uv);
    float2 uv = (input.uv-.5)*crop.xy+.5+crop.zw;
    float2 src = (uv-.5)*(1-2*camera.z)+.5+camera.xy;
    int effect = (int)frame.z;
    if (effect == 0) {
        if (media.z>.5) return float4(sunset(src),1);
        return float4(photo.SampleLevel(linearClamp,(src-.5)*media.xy+.5,0).rgb,1);
    }
    float a = frame.w;
    if (camera.w<100) a*=stencilMap.SampleLevel(linearClamp,src,0).r;
    else if (widget.w>.5) a*=selection.SampleLevel(linearClamp,input.uv,0).r;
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
        float3 water = media.z>.5 ? sunset(src+offset) : photo.SampleLevel(linearClamp,src+offset,0).rgb;
        return colorize(water + float3(.10,.16,.22)*smoothstep(1.2,1.5,wave),a);
    }
    if (effect == 3) { // fog, drifting along a closed path
        float2 drift = float2(sin(theta),cos(theta)*.36);
        float2 x = q*float2(2.5,5);
        float n = noise(x+drift)*.55+noise(x*2.4-drift)*.3+noise(x*5+drift*2)*.15;
        return colorize(float3(.78,.79,.97),a*smoothstep(.58-density*.48,.92,n)*.75);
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
    return colorize(effect==5 ? float3(1,.77,.37) : float3(.86,.92,1), saturate(light)*a);
}
