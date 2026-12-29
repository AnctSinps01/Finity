using System;
using UnityEngine;

namespace FinityDemo
{
    // The camera hosts one set of streams. Switching views disposes the owner
    // before the next view can create renderers or colliders.
    internal abstract class SceneContent : IDisposable
    {
        public BridgeStream Roads { get; protected set; }
        public virtual double GroundLevel(PlanetVector position) => 0;
        public virtual Func<PlanetCell,bool> GroundFilter => null;
        public abstract void Follow(PlanetVector position,bool moving,bool walking);
        public virtual Vector3 Illuminate(Vector3 direction)
        {
            Roads?.UpdateSun(direction);
            return direction;
        }
        public virtual void Dispose() => Roads?.Dispose();
    }

    internal sealed class PlayWorld : SceneContent
    {
        readonly SphericalRoadNetwork world;
        readonly PlanetSpace space;
        bool showUses;
        public CityStream City { get; private set; }
        public ParcelMassStream Masses { get; private set; }
        public bool UsesEnabled => City!=null ? City.Uses.Enabled : showUses;

        public PlayWorld(SphericalRoadNetwork world,PlanetSpace space,Material planet)
        {
            this.world=world;
            this.space=space;
            Roads=new BridgeStream(world.Bridges,space,planet);
        }

        public void ToggleUses()
        {
            if(City!=null)
            {
                City.Uses.Toggle();
                showUses=City.Uses.Enabled;
            }
            else showUses=!showUses;
            Masses?.SetShowUses(showUses);
        }

        public override double GroundLevel(PlanetVector position)
        {
            if(City!=null && City.Air(position.Unit,position.Length-PlanetDetail.EarthRadiusMeters,
                out var floor,out _)) return floor;
            return 0;
        }

        public override void Follow(PlanetVector position,bool moving,bool walking)
        {
            double altitude=position.Length-PlanetDetail.EarthRadiusMeters;
            if(world.Administration.IsCompletedSuccessfully)
            {
                var cities=world.Administration.Result.Cities;
                if(moving && altitude<=CityStream.LoadAltitude+.001)
                {
                    bool created=City==null;
                    City ??= new CityStream(world,cities,space);
                    if(created && showUses!=City.Uses.Enabled) City.Uses.Toggle();
                    showUses=City.Uses.Enabled;
                    City.Follow(position);
                    City.WalkingAt(position,walking);
                }
                else if(City!=null)
                {
                    showUses=City.Uses.Enabled;
                    City.Dispose();
                    City=null;
                }

                float detail=City==null ? 0 : Mathf.SmoothStep(0,1,Mathf.InverseLerp(
                    (float)CityStream.LoadAltitude,4800f,(float)altitude));
                Shader.SetGlobalFloat("_CityDetail",detail);
                Masses ??= new ParcelMassStream(world,cities,space);
                Masses.SetShowUses(showUses);
                Masses.Follow(City,altitude>=0);

                float air=!moving ? 0f : altitude<=12000 ? 1f :
                    Mathf.Clamp01((float)((85000.0-altitude)/73000.0));
                Shader.SetGlobalFloat("_CityFlying",air);
            }
            else
            {
                City?.Dispose();
                City=null;
                Masses?.Dispose();
                Masses=null;
                Shader.SetGlobalFloat("_CityFlying",0f);
                Shader.SetGlobalFloat("_CityDetail",0f);
            }
            Roads.Follow(position,City!=null);
        }

        public override void Dispose()
        {
            City?.Dispose();
            City=null;
            Masses?.Dispose();
            Masses=null;
            Shader.SetGlobalFloat("_CityFlying",0f);
            Shader.SetGlobalFloat("_CityDetail",0f);
            base.Dispose();
        }
    }
}
