using System;
using UnityEngine;

namespace FinityDemo
{
    // The controller owns the position. Only the spawn point is placed analytically.
    public sealed class PlanetWalker : IDisposable
    {
        public const double EyeHeight = 1.7;
        public const float Speed = 2f;
        public NearField Stream { get; }
        public GroundSurface Ground { get; }
        public PlanetVector Feet { get; private set; }
        public bool Grounded { get; private set; }

        readonly PlanetSpace space;
        readonly CharacterController body;
        float verticalSpeed;

        public PlanetWalker(PlanetCells cells, PlanetSpace space, PlanetVector position, double spawnHeight=0,Func<PlanetCell,bool> ground=null,CityStream city=null)
        {
            this.space = space;
            Feet = position.Unit*(PlanetDetail.EarthRadiusMeters+spawnHeight);
            space.Follow(Feet);
            const double radius=500, refresh=16;
            Stream = new NearField(cells,radius,refreshMeters:refresh);
            Ground = new GroundSurface(cells,space,radius,refresh,ground,city);
            Refresh();
            Physics.SyncTransforms();

            var go = new GameObject("Finity Walker");
            go.transform.position = space.Frame.ToLocal(Feet)+Vector3.up*0.05f;
            body = go.AddComponent<CharacterController>();
            body.radius = 0.3f;
            body.height = 1.8f;
            body.center = Vector3.up*0.9f;
            body.stepOffset = 0.25f;
            body.skinWidth = 0.01f;
            body.minMoveDistance = 0;
            Move(Vector3.down*0.1f);
        }

        public void Step(PlanetVector heading, Vector2 input, float dt)
        {
            if (dt<=0) return;
            var up = Feet.Unit;
            var right = up.Cross(heading).Unit;
            var move = Vector2.ClampMagnitude(input,1);
            var tangent = right*move.x + right.Cross(up)*move.y;
            verticalSpeed = Grounded ? -2 : verticalSpeed-9.81f*dt;
            Move(space.Frame.ToLocalDirection(tangent*Speed + up*verticalSpeed)*dt);
        }

        void Move(Vector3 displacement)
        {
            var flags = body.Move(displacement);
            Grounded = (flags & CollisionFlags.Below)!=0;
            var previous = space.Frame;
            Feet = previous.ToGlobal(body.transform.position);
            space.Follow(Feet);
            if ((space.Frame.Origin-previous.Origin).LengthSquared>0)
            {
                // Move the capsule after all static anchors, preserving global feet and velocity.
                body.transform.position = space.Frame.ToLocal(Feet);
                Physics.SyncTransforms();
            }
            Refresh();
        }

        void Refresh()
        {
            Ground.Follow(Feet);
            Stream.Follow(Feet);
        }

        public void Dispose()
        {
            Stream.Clear();
            Ground.Dispose();
            if (body!=null)
            {
                body.enabled = false;
                GroundSurface.Release(body.gameObject);
            }
        }
    }
}
