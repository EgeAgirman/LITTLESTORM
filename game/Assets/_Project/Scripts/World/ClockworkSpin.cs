using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Lightweight continuous rotator for Steampunk brass gears, tree cogwheels, and automaton wind-up keys.
    /// </summary>
    public class ClockworkSpin : MonoBehaviour
    {
        public Vector3 Axis = Vector3.up;
        public float DegreesPerSecond = 28f;

        private void Update()
        {
            transform.Rotate(Axis, DegreesPerSecond * Time.deltaTime, Space.Self);
        }
    }
}
