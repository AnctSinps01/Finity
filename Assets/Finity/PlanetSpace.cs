using System;
using UnityEngine;

namespace FinityDemo
{
    // Planet-centred coordinates in metres, or a direction in the same axes.
    public readonly struct PlanetVector
    {
        public readonly double X, Y, Z;
        public PlanetVector(double x, double y, double z) { X = x; Y = y; Z = z; }
        public Vector3 Float => new Vector3((float)X, (float)Y, (float)Z);
        internal Vector3 Residual => new Vector3((float)(X - (float)X), (float)(Y - (float)Y), (float)(Z - (float)Z));
        public double LengthSquared => Dot(this);
        public double Length => Math.Sqrt(LengthSquared);
        public double Dot(PlanetVector b) => X * b.X + Y * b.Y + Z * b.Z;
        public PlanetVector Cross(PlanetVector b) => new PlanetVector(
            Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public static PlanetVector operator +(PlanetVector a, PlanetVector b) => new PlanetVector(a.X+b.X, a.Y+b.Y, a.Z+b.Z);
        public static PlanetVector operator -(PlanetVector a, PlanetVector b) => new PlanetVector(a.X-b.X, a.Y-b.Y, a.Z-b.Z);
        public static PlanetVector operator *(PlanetVector a, double k) => new PlanetVector(a.X*k, a.Y*k, a.Z*k);

        public PlanetVector Unit
        {
            get
            {
                double length = Length;
                if (!(length > 0) || double.IsInfinity(length)) throw new ArgumentException("Expected a finite direction");
                return this * (1 / length);
            }
        }

        internal PlanetVector Rotated(PlanetVector axis, double sin, double cos) =>
            this * cos + axis.Cross(this) * sin + axis * (axis.Dot(this) * (1 - cos));
    }

    // Snapshot of one rigid tangent frame. Never cast a planet position to float before subtraction.
    public readonly struct PlanetFrame
    {
        public readonly PlanetVector Origin, Right, Up, Forward;
        public Quaternion Rotation => Quaternion.LookRotation(Forward.Float, Up.Float);

        public PlanetFrame(PlanetVector surfaceNormal, PlanetVector forward)
        {
            Up = surfaceNormal.Unit;
            Origin = Up * PlanetDetail.EarthRadiusMeters;
            var right = Up.Cross(forward);
            if (right.LengthSquared < 1e-12)
                right = Up.Cross(Math.Abs(Up.Z) < 0.9 ? new PlanetVector(0,0,1) : new PlanetVector(1,0,0));
            Right = right.Unit;
            Forward = Right.Cross(Up);
        }

        public Vector3 ToLocal(PlanetVector point) => ToLocalDirection(point - Origin);
        public PlanetVector ToGlobal(Vector3 point) => Origin + ToGlobalDirection(point);
        public Vector3 ToLocalDirection(PlanetVector v) => new Vector3(
            (float)Right.Dot(v), (float)Up.Dot(v), (float)Forward.Dot(v));
        public PlanetVector ToGlobalDirection(Vector3 v) => Right * v.x + Up * v.y + Forward * v.z;

        // True arc distance in the requested tangent direction, including curvature.
        public PlanetVector SurfacePoint(double x, double z, double height = 0)
        {
            double distance = Math.Sqrt(x*x + z*z);
            double angle = distance / PlanetDetail.EarthRadiusMeters;
            var normal = distance == 0 ? Up : Up * Math.Cos(angle) +
                (Right * x + Forward * z) * (Math.Sin(angle) / distance);
            return normal * (PlanetDetail.EarthRadiusMeters + height);
        }
    }

    // One per active view. Only loaded chunk roots need to listen for changes.
    public sealed class PlanetSpace
    {
        public const double RebaseMeters = 512;
        public PlanetFrame Frame { get; private set; }
        public event Action<PlanetFrame, PlanetFrame> Rebased;

        public PlanetSpace(PlanetVector normal, PlanetVector forward)
        {
            Frame = new PlanetFrame(normal, forward);
        }

        public void Follow(PlanetVector surfaceDirection)
        {
            var old = Frame;
            var normal = surfaceDirection.Unit;
            if ((normal * PlanetDetail.EarthRadiusMeters - old.Origin).LengthSquared
                < RebaseMeters * RebaseMeters) return;
            Frame = new PlanetFrame(normal, old.Forward);
            Rebased?.Invoke(old, Frame);
        }
    }
}
