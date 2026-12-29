using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    public sealed class BuildingUseView
    {
        readonly int[] counts=new int[8];
        readonly Material material;
        public bool Enabled { get; private set; }
        public int Count(int role)=>counts[role];

        internal BuildingUseView(Material material)
        {
            this.material=material;
            var colors=new Color[counts.Length];
            for(int i=0;i<colors.Length;i++) colors[i]=AtlasView.UseColor(i);
            material.SetColorArray("_UseTints",colors);
        }

        internal void Track(Volume v,int sign)
        {
            if(v.PrimaryUse.HasValue) counts[(int)v.PrimaryUse.Value]+=sign;
        }

        // Both meshes are opaque. Reserve alpha bytes 0..7 for building
        // functions so switching the overlay never rebuilds a mesh.
        internal static Color32 Encode(Volume v,Color32 tint)
        {
            if(v.PrimaryUse.HasValue) tint.a=(byte)v.PrimaryUse.Value;
            return tint;
        }

        public void Toggle()
        {
            Enabled=!Enabled;
            material.SetFloat("_ShowUses",Enabled ? 1 : 0);
        }
    }
}
