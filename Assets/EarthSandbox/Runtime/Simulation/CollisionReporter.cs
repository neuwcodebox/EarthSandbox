using UnityEngine;

namespace EarthSandbox
{
    // Only mobile pieces own a relay. Do not mutate the body or the collider inside this callback.
    sealed class CollisionReporter : MonoBehaviour
    {
        internal Piece Part;
        internal Dynamics Owner;

        void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount==0 || Part.Removed) return;
            var touch=collision.GetContact(0);
            Owner.Contact(Part,collision.collider,touch.point,touch.normal,collision.relativeVelocity);
        }
    }
}
