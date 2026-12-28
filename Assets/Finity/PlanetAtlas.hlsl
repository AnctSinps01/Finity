#ifndef FINITY_ATLAS
#define FINITY_ATLAS
int _PlanMode, _PlanRails;
sampler2D _PlanGeo, _PlanUseA, _PlanUseB, _PlanHistory;
float4 _Works[4], _WorksData[4];
float4 _TrunkAxis, _TownForward;
int _PlanBelt;
float4 _PlanGeo_TexelSize;
float4 _PlanColors[31];

float RockHash(float3 q)
{
    q=frac(q*0.1031);
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}

float RockNoise(float3 p)
{
    float3 i=floor(p), t=frac(p);
    t=t*t*(3-2*t);
    float4 a=float4(RockHash(i),RockHash(i+float3(1,0,0)),RockHash(i+float3(0,1,0)),RockHash(i+float3(1,1,0)));
    i.z+=1;
    float4 b=float4(RockHash(i),RockHash(i+float3(1,0,0)),RockHash(i+float3(0,1,0)),RockHash(i+float3(1,1,0)));
    float4 h=lerp(a,b,t.z);
    float2 row=lerp(h.xz,h.yw,t.x);
    return lerp(row.x,row.y,t.y);
}

float3 RockColor(float3 n)
{
    float stone=RockNoise(n*19)*0.55+RockNoise(n*67)*0.3+RockNoise(n*312)*0.15;
    return lerp(float3(0.38,0.37,0.35),float3(0.69,0.655,0.59),stone);
}

float AtlasLine(float v)
{
    float px=max(fwidth(v),1e-5);
    return saturate(0.9-abs(frac(v+0.5)-0.5)/px)*saturate(1-3*px);
}

float3 AtlasColor(float3 n,float facing)
{
    float2 polar=float2(atan2(n.z,abs(n.x)+abs(n.z)>0 ? n.x : 1)*0.1591549431,atan2(n.y,length(n.xz))*0.318309886);
    float2 uv=(polar+0.5)*float2(1,1-_PlanGeo_TexelSize.y)+_PlanGeo_TexelSize.xy*0.5;
    float4 geo=tex2Dlod(_PlanGeo,float4(uv,0,0));
    if(_PlanMode==99) return geo.rgb;
    float4 change=tex2Dlod(_PlanHistory,float4(uv,0,0));
    float4 a=tex2Dlod(_PlanUseA,float4(uv,0,0));
    float4 b=tex2Dlod(_PlanUseB,float4(uv,0,0));
    float weight=0;
    int place=0;
    float px=max(1e-7,length(fwidth(n)));
    float pin=0;
    [unroll] for(int i=0;i<4;i++)
    {
        float d=length(n-_Works[i].xyz);
        float w=1-smoothstep(0,_Works[i].w,d);
        if(w>weight) { weight=w; place=i; }
        pin=max(pin,saturate(3.1-d/px));
    }
    float4 data=_WorksData[place];
    geo.w=lerp(geo.w,data.x,weight);
    change.y=lerp(change.y,data.y,weight);
    change.z*=1-weight;
    a+=1.25*weight*saturate(1-abs(float4(0,1,2,3)-data.z));
    float3 ink;
    if(_PlanMode==1)
    {
        float best=max(geo.r,max(geo.g,geo.b));
        int id=best==geo.r ? 1 : best==geo.g ? 2 : 3;
        ink=lerp(_PlanColors[0].rgb,_PlanColors[id].rgb,step(0.450001,best)*(0.38+0.62*smoothstep(0.45,0.89,best)));
        ink*=0.89+0.17*best;
        ink+=0.052*AtlasLine(best*5);
    }
    else if(_PlanMode==2)
    {
        int id=0;
        float high=-1,other=-1;
        [unroll] for(int j=0;j<8;j++)
        {
            float v=(j<4 ? a : b)[j%4];
            if(v>high) { other=high; high=v; id=j; }
            else other=max(other,v);
        }
        ink=_PlanColors[4+id].rgb*(0.78+0.28*high);
        ink*=lerp(0.76,1,smoothstep(0,0.018,high-other));
    }
    else if(_PlanMode==3)
    {
        float km=geo.w*10;
        float v=clamp(km<=3 ? km : km<=5 ? 3+(km-3)*0.5 : 4+(km-5)/3,0,5);
        int band=min(4,(int)v);
        ink=lerp(_PlanColors[12+band].rgb,_PlanColors[13+band].rgb,v-band);
        ink*=1-0.22*AtlasLine(km*2);
        ink+=0.08*AtlasLine(km);
    }
    else if(_PlanMode==4)
    {
        float gross=dot(a,1)+dot(b,1);
        int form=weight>0.55 ? (place==3 ? 1 : 2) :
            geo.w<0.19 && change.y<0.42 ? 0 : ((a.y+b.z)*1.65+a.z)>gross*0.72 ? 2 : 1;
        ink=_PlanColors[18+form].rgb*(0.76+0.36*change.y);
    }
    else if(_PlanMode==5)
    {
        int age=change.z>0.65 ? 3 : change.y>0.59 ? 2 : change.x>0.5 ? 0 : 1;
        ink=_PlanColors[21+age].rgb*(0.75+0.34*change.x);
    }
    else
    {
        int gap=change.w>0.58 ? 1 : 0;
        float r=length(n-_Works[0].xyz)*6371000;
        if(r<8800) gap=r<320 ? 5 : 3;
        float3 relative=(n-_Works[3].xyz)*6371000;
        if(abs(dot(relative,_TrunkAxis.xyz)-650)<110 && abs(dot(relative,_TownForward.xyz))<3700) gap=4;
        ink=_PlanColors[25+gap].rgb*(0.8+0.24*change.w);
    }
    float grid=max(AtlasLine(polar.x*24),AtlasLine(polar.y*12));
    float rim=pow(saturate(1-facing),3);
    ink=ink*(0.96-0.34*rim)+grid*0.068+float3(0.16,0.24,0.28)*rim;
    if(_PlanBelt!=0)
    {
        float3 start=_Works[0].xyz-_TrunkAxis.xyz*dot(_Works[0].xyz,_TrunkAxis.xyz);
        float along=dot(n-start,_Works[3].xyz-start)/dot(_Works[3].xyz-start,_Works[3].xyz-start);
        float railDistance=abs(dot(n,_TrunkAxis.xyz))/px;
        float amount=along>=0 && along<=1 ? saturate(1.7-railDistance) : 0;
        if(along<0.03) amount=max(amount,saturate(1.2-length(n-start-_TrunkAxis.xyz*clamp(dot(n,_TrunkAxis.xyz),0,0.001696))/px));
        ink=lerp(ink,float3(1,0.91,0.62),amount);
        ink=lerp(ink,float3(0.99,0.97,0.92),pin);
    }
    return ink;
}
#endif
