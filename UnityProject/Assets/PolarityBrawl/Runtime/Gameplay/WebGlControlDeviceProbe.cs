using System;
using System.Runtime.InteropServices;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Browser-owned modality probe. WebGL defaults to desktop unless JavaScript positively identifies
    /// a touch-capable mobile/coarse device; native mobile platforms do not depend on this bridge.
    /// </summary>
    public static class WebGlControlDeviceProbe
    {
        private static int cachedResult = -1;

        public static bool IsGenuineMobileOrCoarseDevice
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                if (cachedResult >= 0) return cachedResult == 1;
                try
                {
                    cachedResult = PB_Controls_GetMobileDeviceClass() == 1 ? 1 : 0;
                }
                catch (Exception)
                {
                    cachedResult = 0;
                }
                return cachedResult == 1;
#else
                return false;
#endif
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int PB_Controls_GetMobileDeviceClass();
#endif
    }
}
