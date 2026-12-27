using UnityEngine;

namespace FinityDemo
{
    // One per stationary chunk (including its static colliders), not per prop.
    // Always reconstruct from the global pose; never accumulate float shifts.
    [DisallowMultipleComponent]
    public sealed class PlanetAnchor : MonoBehaviour
    {
        PlanetSpace space;
        PlanetVector position;
        Quaternion rotation;

        public void Bind(PlanetSpace target, PlanetVector positionMeters, Quaternion globalRotation)
        {
            if (target == null) throw new System.ArgumentNullException(nameof(target));
            Unbind();
            space = target;
            position = positionMeters;
            rotation = globalRotation;
            if (isActiveAndEnabled) Subscribe();
        }

        public void Unbind()
        {
            if (space != null) space.Rebased -= OnRebased;
            space = null;
        }

        void OnEnable()
        {
            if (space != null) Subscribe();
        }

        void OnDisable()
        {
            if (space != null) space.Rebased -= OnRebased;
        }

        void Subscribe()
        {
            space.Rebased += OnRebased;
            Place(space.Frame);
        }

        void OnRebased(PlanetFrame previous, PlanetFrame next) => Place(next);

        void Place(PlanetFrame frame)
        {
            transform.SetPositionAndRotation(frame.ToLocal(position), Quaternion.Inverse(frame.Rotation) * rotation);
        }
    }
}
