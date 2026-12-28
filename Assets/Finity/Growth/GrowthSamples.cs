using System;

namespace Finity.Growth
{
    public static class GrowthSamples
    {
        public const int Count=6;

        public static CityPlan Create(int index,int seed=20261115)
        {
            var profile=Profile(index,seed);
            const int length=CityPlan.Length;
            return GrowthPlanner.Build(profile,
                (Part.LightWell,new Box(4750,0,0,4960,length,(int)Math.Ceiling(profile.Height*1.25))),
                (Part.Clearance,new Box(7120,0,160,7300,length,340)),
                (Part.Rail,new Box(7180,0,190,7240,length,200)),
                (Part.Rail,new Box(7180,0,290,7240,length,300)));
        }
        public static GrowthProfile Profile(int index, int seed=20261115)
        {
            switch(index)
            {
                case 0: return new GrowthProfile(300,120,seed,new double[]{6,1,0,1,0,0,0,2},history:-.6);
                case 1: return new GrowthProfile(800,200,seed,new double[]{8,0,0,0,0,0,0,2});
                case 2: return new GrowthProfile(1500,350,seed,new double[]{6,0,0,2,0,0,0,2});
                case 3: return new GrowthProfile(3000,600,seed,new double[]{7,0,0,1,0,0,0,2},station:1);
                case 4: return new GrowthProfile(1500,350,seed,new double[]{0,8,1,1,0,0,0,0});
                case 5: return new GrowthProfile(300,2000,seed,new double[]{1,6,0,3,0,0,0,0},mine:true);
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }
}
