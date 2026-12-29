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
        public CityStream City { get; private set; }

        public PlayWorld(SphericalRoadNetwork world,PlanetSpace space,Material planet)
        {
            this.world=world;
            this.space=space;
            Roads=new BridgeStream(world.Bridges,space,planet);
        }

        public override double GroundLevel(PlanetVector position)
        {
            if(City!=null && City.Air(position.Unit,position.Length-PlanetDetail.EarthRadiusMeters,
                out var floor,out _)) return floor;
            return 0;
        }

        public override void Follow(PlanetVector position,bool moving,bool walking)
        {
            if(moving && position.Length-PlanetDetail.EarthRadiusMeters<=12000 &&
                world.Administration.IsCompletedSuccessfully)
            {
                City ??= new CityStream(world,world.Administration.Result.Cities,space);
                City.Follow(position);
                City.WalkingAt(position,walking);
            }
            else
            {
                City?.Dispose();
                City=null;
            }
            Roads.Follow(position,City!=null);
        }

        public override void Dispose()
        {
            City?.Dispose();
            base.Dispose();
        }
    }
}
