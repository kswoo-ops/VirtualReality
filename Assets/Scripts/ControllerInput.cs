using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

namespace FloorPlanVR
{
    // The controller buttons the XR rig leaves free. The rig itself uses the sticks (walk, teleport, turn), the grips (grab),
    // the triggers (press) and A (jump), so A only gets another meaning while jumping is switched off.
    public static class ControllerInput
    {
        public static readonly InputAction Menu = Button("Menu", "<XRController>{LeftHand}/{MenuButton}");
        public static readonly InputAction Turn = Button("Turn piece", "<XRController>{LeftHand}/{PrimaryButton}");   // X
        public static readonly InputAction Undo = Button("Undo", "<XRController>{LeftHand}/{SecondaryButton}");       // Y
        public static readonly InputAction Grow = Button("Grow", "<XRController>{RightHand}/{SecondaryButton}");      // B
        public static readonly InputAction Shrink = Button("Shrink", "<XRController>{RightHand}/{PrimaryButton}");    // A
        public static readonly InputAction LeftStick = Stick("Left stick", "<XRController>{LeftHand}/{Primary2DAxis}");
        public static readonly InputAction RightStick = Stick("Right stick", "<XRController>{RightHand}/{Primary2DAxis}");

        private static readonly string[] walkActions = { "Move", "Teleport Mode", "Teleport Mode Cancel", "Turn", "Snap Turn" };

        private static InputAction Button(string name, string path) => Enabled(new InputAction(name, InputActionType.Button, path));
        private static InputAction Stick(string name, string path) =>
            Enabled(new InputAction(name, InputActionType.Value, path, processors: "stickDeadzone", expectedControlType: "Vector2"));

        private static InputAction Enabled(InputAction action)
        {
            action.Enable();
            return action;
        }

        // While the sticks steer something else they must not move the visitor.
        public static void AllowWalking(bool allowed)
        {
            // Switching the rig's manager on again lets it enable exactly the actions each hand had before.
            foreach (var manager in Object.FindObjectsByType<ControllerInputActionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                manager.enabled = allowed;
            if (allowed)
                return;
            foreach (var rig in Object.FindObjectsByType<InputActionManager>(FindObjectsSortMode.None))
            foreach (InputActionAsset asset in rig.actionAssets.Where(asset => asset != null))
            foreach (InputActionMap map in asset.actionMaps.Where(map => map.name.EndsWith("Locomotion")))
            foreach (InputAction action in map.actions.Where(action => walkActions.Contains(action.name)))
                action.Disable();
        }
    }
}
