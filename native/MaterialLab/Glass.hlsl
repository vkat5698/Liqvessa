// Original Liqvessa material, inspired by optical glass. No Apple implementation/assets.
cbuffer Frame : register(b0) {
    float4 viewport; // physical width,height, logical scale, scene time
    float4 desktop;  // window origin relative to capture, desktop width,height
    float4 optics;   // refraction px, blur px, radius logical px, tint 0..1
    float4 state;    // live desktop, regular material, pointer x,y (logical)
    float4 extras;   // test variation, live texture ready, reserved
    float4 available[8]; // valid output rectangles, physical atlas coordinates
    float4 surfaceColor;
    float4 navigationPane;
};
Texture2D<float4> source : register(t0);
SamplerState linearClamp : register(s0);
struct Vertex { float4 position : SV_Position; };
Vertex VS(uint id : SV_VertexID) {
    Vertex v; v.position = float4(id==2 ? 3 : -1, id==1 ? 3 : -1, 0, 1); return v;
}
float box(float2 p,float2 center,float2 halfSize,float r) {
    float2 q=abs(p-center)-halfSize+r;
    return length(max(q,0))+min(max(q.x,q.y),0)-r;
}
float smoothMin(float a,float b,float k) {
    float h=saturate(.5+.5*(b-a)/k); return lerp(b,a,h)-k*h*(1-h);
}
float sceneDistance(float2 p) {
    if(extras.z>.5){float2 halfSize=viewport.xy/viewport.z*.5;return box(p,halfSize,halfSize,min(optics.z,min(halfSize.x,halfSize.y)));}
    float r=clamp(optics.z,10,100);
    float panel=box(p,float2(480,282),float2(448,190),r);
    float top=box(p,float2(480,42),float2(448,23),23);
    float dock=box(p,float2(456,541),float2(229,39),39);
    float orb=length(p-float2(722+sin(viewport.w*.65)*16,541))-34;
    return min(min(panel,top),smoothMin(dock,orb,44));
}
float opticalDistance(float2 p) {
    if(extras.z>.5&&navigationPane.z>navigationPane.x&&all(p>=navigationPane.xy)&&all(p<navigationPane.zw)) {
        float2 halfSize=(navigationPane.zw-navigationPane.xy)*.5;
        return box(p,(navigationPane.zw+navigationPane.xy)*.5,halfSize,min(8,min(halfSize.x,halfSize.y)));
    }
    return sceneDistance(p);
}
float3 pattern(float2 p) {
    // A test scene with hard detail and typography-like bars, not a fake desktop.
    float2 uv=p/float2(960,620);
    float3 c=lerp(float3(.98,.42,.24),float3(.53,.32,.92),smoothstep(.02,.85,uv.y));
    c=lerp(c,float3(.96,.12,.49),.62*smoothstep(.28,.94,uv.x)*(1-uv.y));
    float wave=uv.y-.58-.12*sin(uv.x*5+viewport.w*.15);
    c+=.2*exp(-abs(wave)*190);
    c+=.08*exp(-abs(wave-.06)*230);
    float grid=step(.94,frac(p.x/56))*step(.94,frac(p.y/56));
    c=lerp(c,float3(.95,.97,1),grid*.25);
    // Sharp objects reveal the lens and actual blur in a repeatable test.
    float tile=box(p,float2(760,280),float2(82,95),22);
    c=lerp(c,float3(.13,.17,.3),saturate(.5-tile));
    float stripe=step(.54,frac((p.y-200)/20));
    if(p.x>704 && p.x<815 && p.y>215 && p.y<345) c=lerp(c,float3(.86,.9,1),stripe*.8);
    float ball=length(p-float2(130+55*sin(viewport.w*.3),300))-78;
    c=lerp(c,float3(.1,.86,.85),saturate(.5-ball));
    return saturate(c);
}
float3 background(float2 physical,float blur) {
    float2 size=state.x>.5 ? desktop.zw : viewport.xy;
    float2 uv=state.x>.5 ? (physical+desktop.xy)/size : physical/size;
    float2 low=0,high=1;
    if(state.x>.5){float best=1e30;float2 at=physical+desktop.xy;
        [unroll]for(int i=0;i<8;i++)if(available[i].z>available[i].x){float2 clamped=clamp(at,available[i].xy+.5,available[i].zw-.5);float2 delta=at-clamped;float distance=dot(delta,delta);if(distance<best){best=distance;low=(available[i].xy+.5)/size;high=(available[i].zw-.5)/size;uv=clamped/size;}}
    }
    float lod=max(0,log2(max(1,blur*.65)));
    if(state.x>.5&&min(min(uv.x-low.x,high.x-uv.x)*size.x,min(uv.y-low.y,high.y-uv.y)*size.y)<blur*2)lod=0;
    float2 stepUV=blur*.38/size;
    float3 c=source.SampleLevel(linearClamp,uv,lod).rgb*.4;
    c+=source.SampleLevel(linearClamp,clamp(uv+stepUV,low,high),lod).rgb*.15;
    c+=source.SampleLevel(linearClamp,clamp(uv-stepUV,low,high),lod).rgb*.15;
    c+=source.SampleLevel(linearClamp,clamp(uv+float2(stepUV.x,-stepUV.y),low,high),lod).rgb*.15;
    c+=source.SampleLevel(linearClamp,clamp(uv+float2(-stepUV.x,stepUV.y),low,high),lod).rgb*.15;
    return c;
}
float4 ScenePS(Vertex v) : SV_Target { return float4(pattern(v.position.xy/viewport.z),1); }
float4 PS(Vertex v) : SV_Target {
    if(state.x>.5 && extras.y<.5) return 0; // No fabricated scene while waiting for desktop capture.
    float2 px=v.position.xy, p=px/viewport.z;
    if(state.x>.5){float2 at=px+desktop.xy;bool valid=false;
        [unroll]for(int i=0;i<8;i++)valid=valid||(at.x>=available[i].x&&at.y>=available[i].y&&at.x<available[i].z&&at.y<available[i].w);
        if(!valid)return 0; // Missing output is transparent, never a black fake capture.
    }
    float d=sceneDistance(p);
    float coverage=saturate(.5-d*viewport.z);
    float shadow=exp(-max(d,0)/11)*.18*(1-coverage);
    float3 outside=state.x>.5 ? 0 : background(px,0);
    float outsideAlpha=state.x>.5 ? shadow : 1;
    if(coverage<.001) return float4(outside*(1-shadow),outsideAlpha);
    if(extras.x==1) return float4(background(px,0),1);
    float opticalD=opticalDistance(p);
    float2 grad=float2(opticalDistance(p+float2(.4,0))-opticalDistance(p-float2(.4,0)),
                      opticalDistance(p+float2(0,.4))-opticalDistance(p-float2(0,.4)));
    float2 normal=grad/max(length(grad),.00001);
    float bevel=exp(-max(-opticalD,0)/17);
    // A convex edge changes sampling position. It never displaces text/icons.
    float lens=extras.x==2 ? 0 : optics.x;
    float2 offset=-normal*lens*bevel*viewport.z;
    // Regular scatters detail more strongly; opacity remains exactly the
    // user's value in both modes, including zero tint at 100% transparency.
    float blur=extras.x==3 ? 0 : optics.y*viewport.z*(1+state.y*.5);
    float2 q=px+offset;
    float3 c=background(q,blur);
    // Restrained chromatic dispersion confined to the outer optical bevel.
    float split=lens*.025*bevel*viewport.z;
    c.r=background(q+normal*split,blur).r;
    c.b=background(q-normal*split,blur).b;
    float lum=dot(c,float3(.2126,.7152,.0722));
    float tint=saturate(optics.w);
    float3 veil=extras.z>.5?surfaceColor.rgb:lerp(float3(.085,.10,.16),float3(.8,.85,.93),smoothstep(.38,.8,lum)*.22);
    c=lerp(c,veil,tint);
    // Compress only the neutral component of a blurred menu backdrop.
    // Preserve chromatic detail and shade the lens edge separately.
    if(extras.w>.5 && tint==0 && blur>0) {
        float neutral=min(c.r,min(c.g,c.b));
        float excess=max(0,neutral-.12);
        float shoulder=excess/(1+12*excess);
        float3 transmitted=shoulder*float3(.88,.96,1.25);
        c+=smoothstep(0,8,blur/viewport.z)*(transmitted-excess);
    }
    float facing=dot(normal,normalize(float2(-.65,-.76)));
    float rim=exp(-abs(opticalD+1.1)/.85);
    float inner=exp(-abs(opticalD+3.4)/2.2);
    float2 pointer=p-state.zw;
    float nearPointer=exp(-dot(pointer,pointer)/25000);
    float whiteRim=(.16+.58*pow(saturate(facing),3)+.3*nearPointer)*rim;
    // Bounded specular blending preserves bright detail and chroma. Adding
    // white and clamping flattened different light backgrounds to solid white.
    float light=min(.85,saturate((whiteRim+inner*.045+.035*bevel*max(facing,0))*.85));
    c=lerp(c,float3(1,1,1),light);
    c*=1-saturate(rim*.12*pow(saturate(-facing),2));
    // Set only for a menu with a verified light foreground on dark glass.
    // Tone-map the backdrop, never the text or the lens sampling coordinates.
    if(extras.w>.5 && tint==0) {
        float3 rgb=saturate(c);
        float3 linearRgb=lerp(rgb/12.92,pow((rgb+.055)/1.055,2.4),step(.04045,rgb));
        float finalLuma=dot(linearRgb,float3(.2126,.7152,.0722));
        if(finalLuma>.05) {
            float compressed=.05+.100*(1-exp(-4*(finalLuma-.05)));
            linearRgb*=compressed/finalLuma;
            c=lerp(linearRgb*12.92,1.055*pow(linearRgb,1.0/2.4)-.055,step(.0031308,linearRgb));
        }
    }
    c=saturate(c);
    float alpha=coverage+outsideAlpha*(1-coverage);
    return float4(c*coverage+outside*(1-shadow)*(1-coverage),alpha);
}
float4 LumaPS(Vertex v) : SV_Target {
    float3 sum=0;
    [unroll] for(int y=0;y<3;y++) [unroll] for(int x=0;x<3;x++)
        sum+=background(float2(170+x*310,160+y*120)*viewport.z,12*viewport.z);
    float l=dot(sum/9,float3(.2126,.7152,.0722));
    return float4(l,l,l,1);
}
