#ifndef FINITY_ADMINISTRATIVE_ATLAS
#define FINITY_ADMINISTRATIVE_ATLAS

// 6 bisectors per L3/L4 parent followed by one RGBA record per L5 address.
// IDs live in exact integer floats. Filtering or mipmaps would invent borders.
Texture2D<float4> _AdminCells;
float4 _AdminPalette[9];
int _AdminLevel, _AdminSelected, _AdminLegacy;

float4 AdminRead(uint i)
{
    return _AdminCells.Load(int3(i&1023u,i>>10u,0));
}

uint4 AdminOwners(float3 basis,float3 offset)
{
    uint path=FindAdaptiveCoarse(basis,offset);
    [unroll] for(uint l=0u;l<2u;l++)
    {
        uint start=6u*(path+(l==0u ? 0u : 4096u));
        uint best=0u;
        [unroll] for(uint c=1u;c<4u;c++)
        {
            float3 plane=AdminRead(start+AdaptivePair(best,c)).xyz;
            if(StableDot(basis,offset,plane)<0) best=c;
        }
        path=4u*path+best;
    }
    return (uint4)AdminRead(122880u+path);
}

float3 AdminColor(float3 basis,float3 offset,float3 dx,float3 dy,float facing)
{
    uint4 owners=AdminOwners(basis,offset);
    uint code=owners[_AdminLevel];
    uint id=code>>4u;
    if(_PlanMode==98) return float3(id&255u,id>>8u,255)/255.0;
    uint4 east=AdminOwners(basis,offset+dx);
    uint4 north=AdminOwners(basis,offset+dy);
    bool edge=code!=east[_AdminLevel] || code!=north[_AdminLevel];
    bool chosen=id==(uint)_AdminSelected;
    float3 ink=_AdminPalette[code&15u].rgb;
    float km=max(length(dx),length(dy))*6371;
    if(chosen) ink=lerp(ink,float3(1,.72,.31),.84);
    if(_AdminLegacy!=0 && _AdminLevel>0)
    {
        int child=max(0,_AdminLevel-1);
        uint inner=owners[child];
        ink*=.94+.012*(inner&7u);
        if(inner!=east[child] || inner!=north[child])
            ink=lerp(ink,float3(.96,.93,.80),.58*(1-smoothstep(6,25,km)));
    }
    if(edge)
    {
        bool hit=chosen || (east[_AdminLevel]>>4u)==(uint)_AdminSelected || (north[_AdminLevel]>>4u)==(uint)_AdminSelected;
        ink=hit ? float3(1,.96,.74) : lerp(ink,float3(.034,.069,.088),.82);
    }
    float rim=pow(saturate(1-facing),3);
    return ink*(1-.48*rim)+float3(.09,.16,.2)*rim;
}
#endif
