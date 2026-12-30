// Colors here are display-referred for the painted atlas. The radiance buffer is
// separate, unclamped and premultiplied. WPF expects premultiplied BGRA output.
cbuffer Scene : register(b0) {
    float2 frameSize; float worldWidth; float centreZ;
    float time; float glowLevel; float lightBackground; float spare;
}
Texture2D<float4> albedo : register(t0);
Texture2D<float4> lightmap : register(t1);
Texture2D<float4> masks : register(t2);
Texture2D<float4> noiseMap : register(t3);
Texture2D<float4> surface : register(t4);
Texture2D<float4> radiance : register(t5);
Texture2D<float> sceneDepth : register(t6);
SamplerState bounded : register(s0);
SamplerState repeatUV : register(s1);

struct Input {
    float3 p : POSITION; float3 n : NORMAL;
    float2 uv : TEXCOORD0; float4 aux : TEXCOORD1;
};
struct Varying {
    float4 p : SV_POSITION; float3 n : NORMAL;
    float2 uv : TEXCOORD0; float4 aux : TEXCOORD1;
    float3 world : TEXCOORD2;
};
struct Layers { float4 color : SV_Target0; float4 light : SV_Target1; };
Varying ModelVS(Input v) {
    Varying o;
    o.p=float4(v.p.x*2.0/worldWidth,(v.p.z-centreZ)*2.0*frameSize.x/(frameSize.y*worldWidth),.5+v.p.y*.38,1);
    o.uv=v.uv;o.aux=v.aux;o.n=v.n;o.world=v.p;
    return o;
}
Layers lit(float3 color,float a,float3 energy) {
    Layers t;t.color=float4(color*a,a);t.light=float4(energy*a,a);return t;
}
float sq(float x){return x*x;}

Layers ModelPS(Varying v) {
    float2 uv=v.uv;
    float type=v.aux.x;
    float3 n=normalize(v.n+float3(.00001,0,0));
    float incidence=saturate(abs(n.y));
    float rim=pow(1.0-incidence,2.2);
    float3 ice=float3(.74,.84,1);
    float3 pearl=float3(1,.97,.88);
    if(type<.5) {
        float3 paint=albedo.Sample(bounded,uv).rgb;
        float4 lm=lightmap.Sample(bounded,uv);
        float4 m=masks.Sample(bounded,uv);
        float up=saturate(.5+dot(n,float3(-.44,-.33,.83))*.5);
        float moonSide=saturate(.45-n.x*.42+n.z*.45);
        float sparkle=sin(v.aux.z*16+v.world.x*7-time*1.85)*.5+.5;
        float shadow=smoothstep(.18,.77,up);
        // Use the actual dye values, preserving the very dark blue hem and warm yellow inlays.
        float cream=smoothstep(.008,.093,paint.r-paint.b+.028)*smoothstep(.69,.97,paint.g);
        float pink=saturate((paint.r-paint.g-.015)*6.0);
        float blue=smoothstep(.31,.79,paint.b-paint.r);
        float white=smoothstep(.83,.988,min(paint.r,paint.g));
        float gold=cream*(1-pink);
        float feature=(1-m.g)*smoothstep(.73,.94,paint.g);
        float shade=.19+.107*shadow+.073*m.r+.035*m.b+.044*lm.b;
        shade*=1-.62*blue;
        float3 c=lerp(paint,float3(.92,.976,1.03),shade);
        c+=float3(.035,.043,.020)*(1-white)*(1-.60*blue);
        c+=float3(.030,.027,.018)*lm.b*(.65+.35*sparkle);
        c+=float3(.011,.023,.015)*m.a*moonSide;
        c=lerp(c,lerp(float3(.971,.843,.982),float3(.909,.766,.966),pink),pink*.65);
        c=lerp(c,lerp(paint,float3(1,.988,.854),.25),gold*.89);
        // The eye and forehead moon are painted into the head. Light each independently.
        float forehead=feature*smoothstep(.56,.61,uv.x)*(1-smoothstep(.645,.69,uv.x))*
                        smoothstep(.206,.252,uv.y)*(1-smoothstep(.279,.315,uv.y));
        c=lerp(c,float3(1,.989,.863),forehead*.92);
        c=lerp(c,float3(1,1,1),feature*(1-gold)*.80);
        float edge=rim*(.67+.22*moonSide);
        c=lerp(c,float3(.986,.993,1),edge*(1-.5*gold));
        float silk=smoothstep(.42,.52,lm.a)*(1-smoothstep(.55,.68,lm.a));
        c+=float3(.076,.072,.054)*silk*sq(sparkle)*m.r;
        // Cool grazing highlights over the lower vane, with a warm moving penumbra.
        float veil=lm.b*silk*m.a;
        c=lerp(c,float3(.965,.954,1),veil*(.23+.09*sq(sparkle))*(1-white));
        c=lerp(c,float3(.98,.96,1),(.05+.064*shadow)*m.r*(1-blue));
        c=lerp(c,float3(.919,.917,1),.145*(1-incidence)*(1-cream)*(1-blue));
        // Keep the low skirt's warm trim visible next to the white seams. The
        // blue lining sits deeper behind the raised cape, away from the moon.
        float lining=(1-smoothstep(.374,.399,uv.y))*smoothstep(.203,.225,uv.y)*
                     (1-smoothstep(.128,.164,v.aux.z))*smoothstep(.241,.271,uv.x)*(1-smoothstep(.44,.475,uv.x));
        float trim=lining*gold;
        c=lerp(c,float3(.343,.357,.784)+.061*shadow,blue*lining*.68);
        c=lerp(c,float3(1,.957,.694),.82*trim);
        float wing=smoothstep(.69,.84,uv.x)*smoothstep(.41,.57,uv.y);
        c=lerp(c,float3(.88,.868,.996),wing*(.045+.082*(1-incidence))*(1-gold));
        float shine=(.034+.17*lm.b+.072*m.b+.035*silk*sq(sparkle))*(1-.6*blue);
        float3 energy=ice*(shine+.74*rim)+lerp(float3(.91,.94,1),pearl,gold)*(.39*feature+.17*white+.16*gold)+float3(.44,.35,.12)*trim;
        return lit(saturate(c),1,energy);
    }
    if(type<1.5) {
        // Bind height stays with the crescent during turns. The upper horn is cool,
        // the lower section warms toward vanilla. The silhouette is a white bevel.
        float h=saturate((v.aux.z-.252)/.44);
        float warm=1-smoothstep(.18,.82,h);
        float glint=pow(saturate(.5+.5*cos(h*9.8+time*1.12)),7);
        float3 frost=lerp(float3(.615,.683,.938),float3(.90,.89,1),.27+glint*.27);
        float3 c=lerp(frost,float3(1,.978,.810),warm);
        c=lerp(c,float3(1,1,.98),saturate(.19+.75*rim+.135*glint));
        float3 glow=lerp(float3(.71,.74,1),float3(1,.91,.64),warm);
        return lit(c,1,glow*(1.87+warm*1.04+rim*1.35+glint*.54));
    }
    if(type<2.5) {
        // Original strips with authored alpha. Dust is advected down the UVs.
        float u=saturate((uv.x-.0097)*1.0304);
        float f=saturate((uv.y-.0086)*1.0256);
        float x=abs(2*u-1);
        float4 stream=noiseMap.Sample(repeatUV,float2(uv.x*.66+v.aux.w*.19,f*2.25-time*.118));
        float edge=1-smoothstep(.81,1,x);
        float flow=pow(saturate(.52+.48*cos(11*f-time*2.15+v.aux.w*.77+stream.r*.7)),3);
        float dust=smoothstep(.65,.83,stream.g)*smoothstep(.37,.64,stream.b);
        float a=(1-.31*smoothstep(.64,.98,f))*(.87+stream.r*.21)*pow(saturate(v.aux.y),.58);
        a*=edge*(.88+.12*flow);
        float3 c=lerp(float3(1,.995,.934),float3(.754,.786,.978),smoothstep(.57,.97,f));
        c+=.095*flow+.24*dust+.13*smoothstep(.60,.89,x);
        return lit(saturate(c),a,lerp(pearl,ice,f)*(.99+.53*flow+2.1*dust+.14*stream.r));
    }
    if(type<3.5) {
        // A narrow travelling glint, parameterized along the tilted moon plane.
        float x=abs(uv.x);
        float core=exp2(-9*sq(x))*.90;
        float penumbra=exp2(-3*sq(x))*.28;
        float a=v.aux.y*saturate(core+penumbra)*(1-smoothstep(.75,1,x));
        return lit(lerp(float3(1,1,.94),ice,v.aux.w),a,lerp(pearl,ice,v.aux.w)*2.6);
    }
    // Small camera-facing stars stay round at edge-on viewing angles.
    float2 q=abs(uv);
    float r2=dot(q,q);
    float rays=exp2(-sq(q.x*24)*1.2-sq(q.y*2.35))+exp2(-sq(q.y*24)*1.2-sq(q.x*3));
    float hot=exp2(-r2*43);
    float airy=exp2(-r2*5.9);
    float halo=saturate(hot+rays*v.aux.z*.91+.195*airy)*(1-smoothstep(.65,.98,r2));
    float3 t=lerp(float3(1,.98,.88),float3(.78,.86,1),v.aux.w);
    return lit(lerp(t,float3(1,1,1),hot),halo*v.aux.y,t*(1.7+hot*2.9));
}
struct Screen {float4 p:SV_POSITION;float2 uv:TEXCOORD0;};
Screen QuadVS(uint id:SV_VertexID) {
    Screen o;o.uv=float2((id<<1)&2,id&2);
    o.p=float4(o.uv*float2(2,-2)+float2(-1,1),0,1);return o;
}
float3 soft(float2 uv,float lod,float2 d) {
    return (radiance.SampleLevel(bounded,uv+float2(d.x,d.y),lod).rgb+
            radiance.SampleLevel(bounded,uv+float2(-d.x,d.y),lod).rgb+
            radiance.SampleLevel(bounded,uv+float2(d.x,-d.y),lod).rgb+
            radiance.SampleLevel(bounded,uv-d,lod).rgb)*.25;
}
float4 ResolvePS(Screen input):SV_Target {
    float2 uv=input.uv;
    float2 px=1/frameSize;
    float4 base=surface.SampleLevel(bounded,uv,0);
    float s=max(.45,frameSize.x/490.0);
    float l=log2(s);
    // Soft lobes have fixed angular size, independent of desktop DPI.
    float3 narrow=soft(uv,1.65+l,px*1.05*s);
    float3 medium=soft(uv,3.31+l,px*2.8*s);
    float3 broad=soft(uv,4.68+l,px*7.4*s);
    float3 haze=soft(uv,5.75+l,px*16*s);
    float3 bloom=(narrow*.39+medium*.42+broad*.57+haze*.40)*glowLevel;
    // Suppress a hard rectangular cutoff on the absolute outermost pixels.
    float2 d=min(uv,1-uv)*frameSize;
    bloom*=smoothstep(0,max(4,12*s),min(d.x,d.y));
    // Depth discontinuities pick out the feather, skirt and head when they overlap.
    float depth=sceneDepth.SampleLevel(bounded,uv,0);
    float2 off=px*max(.82,1.11*s);
    float farthest=max(max(sceneDepth.SampleLevel(bounded,uv+float2(off.x,0),0),
                           sceneDepth.SampleLevel(bounded,uv-float2(off.x,0),0)),
                       max(sceneDepth.SampleLevel(bounded,uv+float2(0,off.y),0),
                           sceneDepth.SampleLevel(bounded,uv-float2(0,off.y),0)));
    float contour=smoothstep(.009,.033,farthest-depth);
    float3 inside=base.rgb+(base.a-base.rgb)*saturate(contour*.49+min(bloom*.25,.30));
    float level=max(bloom.r,max(bloom.g,bloom.b));
    float opacity=(1-exp2(-level*1.45));
    float3 tint=lerp(float3(.89,.91,1),bloom/max(.0001,level),.74);
    // Optional cool penumbra for light applications. No desktop capture or color sampling.
    float pen=0;
    if(lightBackground>.5) {
        float nearCover=radiance.SampleLevel(bounded,uv,1.54+l).a;
        float farCover=radiance.SampleLevel(bounded,uv,3.31+l).a;
        pen=.43*smoothstep(.037,.53,nearCover)+.27*smoothstep(.025,.57,farCover);
        pen*=smoothstep(0,4,min(d.x,d.y));
    }
    float outer=(pen+(1-pen)*opacity)*(1-base.a);
    float alpha=base.a+outer;
    float3 outside=(pen*float3(.364,.440,.728)+(1-pen)*opacity*tint)*(1-base.a);
    return float4(min(inside+outside,alpha),alpha);
}
