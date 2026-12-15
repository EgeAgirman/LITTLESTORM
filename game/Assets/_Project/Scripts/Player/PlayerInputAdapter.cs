using UnityEngine;
using UnityEngine.InputSystem;

namespace LittleStorm.Player
{
    public interface IPlayerInputSource
    {
        Vector2 MoveAxis { get; }
        bool ConsumeDashPressed();
    }

    /// <summary>
    /// Keyboard/Gamepad input adapter with virtual touch/joystick hooks
    /// so desktop and mobile controls share the exact same player controller.
    /// </summary>
    public class PlayerInputAdapter : MonoBehaviour, IPlayerInputSource
    {
        private Vector2 virtualMoveAxis;
        private bool dashQueued;

        public Vector2 MoveAxis { get; private set; }

        private void Update()
        {
            Vector2 move = Vector2.zero;

            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) move.y += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) move.y -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) move.x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) move.x -= 1f;

                if (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.leftShiftKey.wasPressedThisFrame)
                {
                    dashQueued = true;
                }
            }

            if (Gamepad.current != null)
            {
                Vector2 stick = Gamepad.current.leftStick.ReadValue();
                if (stick.sqrMagnitude > 0.04f)
                {
                    move = stick;
                }

                if (Gamepad.current.buttonSouth.wasPressedThisFrame || Gamepad.current.rightShoulder.wasPressedThisFrame)
                {
                    dashQueued = true;
                }
            }

            if (virtualMoveAxis.sqrMagnitude > 0.01f)
            {
                move = virtualMoveAxis;
            }

            MoveAxis = Vector2.ClampMagnitude(move, 1f);
        }

        public bool ConsumeDashPressed()
        {
            if (!dashQueued) return false;
            dashQueued = false;
            return true;
        }

        // Hook for on-screen mobile virtual joystick
        public void SetVirtualMoveInput(Vector2 axis) => virtualMoveAxis = Vector2.ClampMagnitude(axis, 1f);

        // Hook for on-screen mobile dash button
        public void TriggerVirtualDash() => dashQueued = true;
    }
}
