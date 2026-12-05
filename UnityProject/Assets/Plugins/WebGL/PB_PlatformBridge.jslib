mergeInto(LibraryManager.library, {
  PB_Platform_Initialize: function (receiverPointer) {
    var receiver = UTF8ToString(receiverPointer);
    try {
      if (window.PolarityBrawlPlatform &&
          typeof window.PolarityBrawlPlatform.initialize === "function") {
        window.PolarityBrawlPlatform.initialize(receiver);
        return;
      }
    } catch (_) {
      // The browser fallback below keeps the player usable when the host adapter is unavailable.
    }

    try {
      SendMessage(receiver, "OnPlatformInitialized", JSON.stringify({
        provider: "browser",
        locale: (navigator.languages && navigator.languages[0]) || navigator.language || "en"
      }));
    } catch (_) {
      // Unity remains playable with its deterministic English fallback.
    }
  },

  PB_Platform_MarkReady: function () {
    try {
      if (window.PolarityBrawlPlatform &&
          typeof window.PolarityBrawlPlatform.markReady === "function")
        window.PolarityBrawlPlatform.markReady();
    } catch (_) {
      // Platform telemetry must never prevent local gameplay.
    }
  },

  PB_Platform_SetGameplayRequested: function (requested) {
    try {
      if (window.PolarityBrawlPlatform &&
          typeof window.PolarityBrawlPlatform.setGameplayRequested === "function")
        window.PolarityBrawlPlatform.setGameplayRequested(requested === 1);
    } catch (_) {
      // Platform telemetry must never prevent local gameplay.
    }
  },

  PB_Platform_SetGameplayActive: function (active) {
    try {
      if (window.PolarityBrawlPlatform &&
          typeof window.PolarityBrawlPlatform.setGameplayActive === "function")
        window.PolarityBrawlPlatform.setGameplayActive(active === 1);
    } catch (_) {
      // Platform telemetry must never prevent local gameplay.
    }
  },

  PB_Platform_GetDevicePixelRatio: function () {
    try {
      return Math.max(1, window.devicePixelRatio || 1);
    } catch (_) {
      return 1;
    }
  }
});
