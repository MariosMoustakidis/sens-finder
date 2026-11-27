using SensFinder.Core;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SensFinder
{
    /// <summary>
    /// Turns raw mouse counts into view rotation exactly like Source/Unreal shooters do:
    /// degrees = counts * sens * yaw. No smoothing, no acceleration, no frame-time scaling.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class PlayerLook : MonoBehaviour
    {
        public double DegPerCount = 0.022;
        public bool InputEnabled;
        public double PitchLimit = 89.0;

        /// <summary>Unwrapped yaw (keeps counting past 360) and pitch, in degrees.</summary>
        public double Yaw;
        public double Pitch;

        /// <summary>Raw counts accumulated since the last ResetCounters(), for the calibration screen.</summary>
        public double CountsX;
        public double CountsY;

        public Vec2d Aim { get { return new Vec2d(Yaw, Pitch); } }

        public static bool InputAvailable
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                return Mouse.current != null;
#else
                return false;
#endif
            }
        }

        public void ResetCounters()
        {
            CountsX = 0;
            CountsY = 0;
        }

        public void ResetPitch()
        {
            Pitch = 0;
            Apply();
        }

        /// <summary>Face straight ahead (the marker pole / centre of the play area).</summary>
        public void ResetView()
        {
            Yaw = 0;
            Pitch = 0;
            Apply();
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            if (InputEnabled && mouse != null)
            {
                // On Windows the Input System reads mouse delta from WM_INPUT raw input:
                // device counts with no OS pointer speed or acceleration.
                Vector2 d = mouse.delta.ReadValue();
                CountsX += d.x;
                CountsY += d.y;
                Yaw += d.x * DegPerCount;
                Pitch += d.y * DegPerCount;
                if (Pitch > PitchLimit) Pitch = PitchLimit;
                if (Pitch < -PitchLimit) Pitch = -PitchLimit;
            }
#endif
            Apply();
        }

        void Apply()
        {
            float yaw = (float)(Yaw % 360.0);
            transform.rotation = Quaternion.Euler((float)-Pitch, yaw, 0f);
        }
    }
}
