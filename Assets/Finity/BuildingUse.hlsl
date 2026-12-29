float _ShowUses;
float4 _UseTints[8];

float3 BuildingUseColor(float alpha, float3 n, float sun)
{
    int role=(int)round(saturate(alpha)*255);
    float3 tint=role<8 ? _UseTints[min(role,7)].rgb : float3(.28,.32,.35);
    return tint*(.72+.16*n.y+.10*n.x+.23*sun);
}
