#nullable disable
using UnityEngine;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// MonoBehaviour host ticking EwDrawerShell once per frame using unscaled time
    /// so drawer animations and panels remain responsive while tactically paused.
    /// </summary>
    internal sealed class EwDrawerHost : MonoBehaviour
    {
        private void Update()
        {
            EwDrawerShell.Tick(Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            EwDrawerShell.Shutdown();
        }
    }
}
