using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Extra action for the approved C4e Bed_E spot. The existing C3 controller
    /// still owns input, selection and popups for all other interactables.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MiniFarmInteractionSpot))]
    public sealed class MiniFarmBedSleepAction : MonoBehaviour
    {
        public bool TrySleep()
        {
            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            return clock != null && clock.TrySleepAtBed();
        }
    }
}
