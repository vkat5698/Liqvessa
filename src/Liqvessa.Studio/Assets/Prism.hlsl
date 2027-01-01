cbuffer Params : register(b0) { float4 Frame; };
float glow(float x) {return 1/(1+x*x);}
float3 ribbon(float3 bg,float x,float y,float width,float t,float phase){
    float u=y/width;
    float rim=1-abs(u);
    float turn=sin(x*4.4+t*.54+phase);
    float3 blue=float3(.075,.36,1);
    float3 violet=float3(.59,.105,1);
    float3 fire=float3(1,.46,.24);
    float3 glass=lerp(blue,violet,.5+.5*sin(6*x+phase+t*.32+u*1.6));
    float focus=glow(4.5*sin(3.1*x-t*.48+phase));
    float edge=glow(16*rim)+.58*glow(45*rim);
    float3 halo=bg+glass*(.055*glow(rim*3)+.09*edge);
    if(rim<-.02)return halo;
    float n=asin(clamp(u,-1,1));
    float a=n+turn*.83+.22*sin(t*.4-5*x);
    float caustic=glow(9*(a-.52))+.68*glow(20*(a+.29));
    float streak=glow(60*(a-.72))+.7*glow(80*(a+.66));
    float3 light=lerp(glass,fire,.78*glow(3*(turn-.65+u*.36)));
    float3 c=bg*(.18+.48*glow(3*a))+glass*(.10+.26*glow(3*(n+turn)));
    c+=light*(edge*.88+caustic*.94+streak*.67+glow(4*a)*.28);
    c+=float3(.65,.85,1)*(.31+focus)*(.72*edge+streak*.72+caustic*.66);
    c+=glass.bgr*glow((rim-.07-.055*turn)*85)*.45;
    return lerp(halo,c,smoothstep(-.012,.012,rim));
}
float4 main(float4 position:SV_POSITION,float4 scene:SCENE_POSITION):SV_TARGET{
    float2 uv=scene.xy/Frame.xy;
    float t=Frame.z;
    float x=(uv.x-.74)*clamp(Frame.x/Frame.y,1,2.1);
    float y=uv.y-.32;
    float3 c=float3(.012,.018,.079)+float3(.045,.054,.15)*glow(y*4+x*2);
    float bend=sin(t*.46);
    float w=.10+.044*sin(x*5+t*.4);
    c=ribbon(c,x,y-.10-.25*sin(5*x+t*.35+1.6),.072+.035*cos(7*x+t*.31),t,3.8);
    c=ribbon(c,x,y-.20*sin(x*5.2+t*.38+.45)+.06,w,t,1.3);
    c=ribbon(c,x,y+x*.55+.08*sin(x*5+t*.32)+.064*bend,.118+.039*sin(x*6-t*.55),t,.18);
    return float4(saturate(c),1);
}
