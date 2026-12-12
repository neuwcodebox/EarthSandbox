using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthSandbox
{
    /// <summary>The lens and controls use wall time, including during a paused simulation.</summary>
    public sealed class Observer
    {
        public readonly Camera Lens;
        public Vector3 Position => Lens.transform.position;
        float yaw, pitch;
        Vector3 velocity;

        public Observer(Camera lens)
        {
            Lens = lens;
            Lens.nearClipPlane = 0.055f;
            Lens.farClipPlane = 18000;
            SetView(new Vector3(-14, 11, -18), Vector3.zero);
        }

        public void SetView(Vector3 eye, Vector3 target, float fov = 55)
        {
            var dir = (target - eye).normalized;
            yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            pitch = -Mathf.Asin(dir.y) * Mathf.Rad2Deg;
            Lens.fieldOfView = fov;
            Lens.transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0));
            velocity = Vector3.zero;
        }

        public void Fly(Vector3 localMove, Vector2 look, float speed, float dt)
        {
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -89.9f, 89.9f);
            var rotation = Quaternion.Euler(pitch, yaw, 0);
            var vertical = localMove.y;
            localMove.y = 0;
            Vector3 movement = rotation * localMove + Vector3.up * vertical;
            velocity = Vector3.Lerp(velocity, movement.normalized * speed, 1 - Mathf.Exp(-14 * dt));
            Lens.transform.SetPositionAndRotation(Position + dt * velocity, rotation);
        }

        public void ReadInput(float dt)
        {
            var k = Keyboard.current;
            var m = Mouse.current;
            if (k == null || m == null) return;
            var motion = new Vector3(k.dKey.ReadValue() - k.aKey.ReadValue(),
                k.eKey.ReadValue() - k.qKey.ReadValue(), k.wKey.ReadValue() - k.sKey.ReadValue());
            var delta = m.rightButton.isPressed ? m.delta.ReadValue() * (0.125f * Lens.fieldOfView / 55) : Vector2.zero;
            Fly(motion, delta, k.shiftKey.isPressed ? 54 : k.ctrlKey.isPressed ? 1.5f : 11, dt);
        }
    }
}
