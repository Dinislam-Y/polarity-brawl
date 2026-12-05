mergeInto(LibraryManager.library, {
  PB_RC_PublishStatus: function (jsonPointer) {
    var json = UTF8ToString(jsonPointer);
    try {
      window.PB_RC_STATUS = JSON.parse(json);
    } catch (error) {
      window.PB_RC_STATUS = {
        schema: "polarity-brawl.rc-acceptance",
        schemaVersion: 1,
        phase: "bridge",
        status: "INVALID_JSON",
        bridgeError: String(error),
        rawJson: json
      };
    }
    console.log("[PB_RC_STATUS] " + JSON.stringify(window.PB_RC_STATUS));
    try {
      window.dispatchEvent(new CustomEvent("PB_RC_STATUS", { detail: window.PB_RC_STATUS }));
    } catch (_) {
      // CustomEvent is evidence convenience only; window.PB_RC_STATUS remains authoritative.
    }
  },

  PB_RC_GetUserAgent: function () {
    var value = (typeof navigator !== "undefined" && navigator.userAgent)
      ? navigator.userAgent
      : "unavailable-webgl-user-agent";
    var size = lengthBytesUTF8(value) + 1;
    var buffer = _malloc(size);
    stringToUTF8(value, buffer, size);
    return buffer;
  },

  PB_Controls_GetMobileDeviceClass: function () {
    // Unity's Input.touchSupported is ambiguous in WebGL and is true in some fine-pointer desktop
    // browsers. Only a positive browser capability/identity result may enable the mobile controls.
    try {
      var nav = (typeof navigator !== "undefined") ? navigator : {};
      var maxTouchPoints = Number(nav.maxTouchPoints || nav.msMaxTouchPoints || 0);
      var coarse = typeof window !== "undefined" && typeof window.matchMedia === "function"
        ? window.matchMedia("(pointer: coarse)").matches
        : false;
      var fine = typeof window !== "undefined" && typeof window.matchMedia === "function"
        ? window.matchMedia("(pointer: fine)").matches
        : false;
      var userAgent = String(nav.userAgent || "");
      var platform = String(nav.platform || "");
      var uaMobile = !!(nav.userAgentData && nav.userAgentData.mobile) ||
        /Android|webOS|iPhone|iPad|iPod|BlackBerry|IEMobile|Opera Mini|Mobile/i.test(userAgent);
      var iPadOs = maxTouchPoints > 1 &&
        (platform === "MacIntel" || /Macintosh/i.test(userAgent));
      // A touchscreen desktop remains a desktop; coarse pointing alone is not
      // a phone/tablet identity. iPadOS retains its explicit desktop-UA exception.
      var mobile = maxTouchPoints > 0 && (uaMobile || iPadOs);

      if (typeof window !== "undefined") {
        window.PB_CONTROL_DEVICE_PROFILE = {
          mobile: mobile,
          maxTouchPoints: maxTouchPoints,
          coarsePointer: coarse,
          finePointer: fine,
          mobileUserAgent: uaMobile,
          iPadOS: iPadOs
        };
      }
      return mobile ? 1 : 0;
    } catch (_) {
      // A missing/blocked browser API must never expose the joystick on desktop.
      return 0;
    }
  }
});
