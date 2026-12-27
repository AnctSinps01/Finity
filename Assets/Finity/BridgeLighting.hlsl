float _BridgeAir, _BridgeCutoff;
float3 _BridgeCenter, _BridgeLight;
sampler2D _BridgeHeights;
float4 _BridgeHeights_TexelSize;

float2 BridgeSunUV(float3 p)
{
    return (p.xz-_BridgeCenter.xz-p.y*_BridgeLight.xz/max(0.05,_BridgeLight.y))/1850+0.5;
}

float BridgeSun(float3 p)
{
    float2 uv=BridgeSunUV(p);
    float2 texel=_BridgeHeights_TexelSize.xy;
    float2 f=frac(uv*_BridgeHeights_TexelSize.zw-0.5);
    float2 a=uv-f*texel;
    float4 h=float4(tex2Dlod(_BridgeHeights,float4(a,0,0)).r,
        tex2Dlod(_BridgeHeights,float4(a+float2(texel.x,0),0,0)).r,
        tex2Dlod(_BridgeHeights,float4(a+float2(0,texel.y),0,0)).r,
        tex2Dlod(_BridgeHeights,float4(a+texel,0,0)).r);
    float4 visible=step(h,p.y+1.1);
    float exposure=lerp(lerp(visible.x,visible.y,f.x),lerp(visible.z,visible.w,f.x),f.y);
    float2 border=abs(uv-0.5);
    return lerp(exposure,1,smoothstep(0.37,0.5,max(border.x,border.y)));
}

float3 BridgeHaze(float3 surface,float3 ray,float metres)
{
    float sun=saturate(dot(ray,_BridgeLight));
    float light=smoothstep(-0.08,0.18,_BridgeLight.y);
    float3 sky=lerp(float3(0.83,0.83,0.789),float3(0.35,0.5,0.615),sqrt(saturate(ray.y*1.45)));
    sky=lerp(sky,float3(0.55,0.624,0.664),smoothstep(0.02,0.68,-ray.y));
    sky+=float3(1,0.78,0.51)*(0.18*pow(sun,5)+0.56*pow(sun,120)+0.65*smoothstep(0.99992,0.99996,sun));
    sky=lerp(float3(0.043,0.064,0.091),sky,light);
    float fog=1-exp2(-metres/720);
    return lerp(surface,sky,_BridgeAir*lerp(fog,1,smoothstep(1400,2240,metres)));
}
