mergeInto(LibraryManager.library, {
  PB_Publication_Initialize: function (receiverPointer) {
    var receiver = UTF8ToString(receiverPointer);
    var emptyProfile = function () {
      return { version: 2, name: "", nameUpdatedAt: 0, locale: "", localeUpdatedAt: 0,
        selectedMode: 0, selectedAppearance: "", selectedArena: "", selectionUpdatedAt: 0,
        bestScoreHalfUnits: 0, tutorialCompleted: false, grants: [],
        campaign: { version: 1, coins: 0, highestUnlockedLevel: 1,
          levelRecords: [], ownedCosmetics: [], transactions: [],
          claimedTransactionIds: [], pendingCloudOperations: [] } };
    };
    var service = window.PolarityBrawlPublication;
    if (!service) {
      SendMessage(receiver, "OnPublicationChanged", JSON.stringify({
        status: { initialized: true, storage: "unavailable", cloud: "unavailable", ad: "unavailable", error: "publication-script-missing" },
        profile: emptyProfile()
      }));
      return;
    }
    service.subscribe(function (snapshot) {
      SendMessage(receiver, "OnPublicationChanged", JSON.stringify(snapshot));
    });
    service.initialize().catch(function () {
      SendMessage(receiver, "OnPublicationChanged", JSON.stringify({
        status: { initialized: true, storage: "unavailable", cloud: "unavailable", ad: "unavailable", error: "publication-init-failed" },
        profile: emptyProfile()
      }));
    });
  },
  PB_Publication_RequestReward: function (receiverPointer, requestPointer, placementPointer, itemPointer) {
    var receiver = UTF8ToString(receiverPointer);
    var requestId = UTF8ToString(requestPointer);
    var placement = UTF8ToString(placementPointer);
    var item = UTF8ToString(itemPointer);
    Promise.resolve().then(function () {
      if (!window.PolarityBrawlPublication) throw new Error("publication-unavailable");
      return window.PolarityBrawlPublication.requestReward(placement, item, true);
    }).catch(function () { return { state: "failed", error: "publication-request-failed" }; })
      .then(function (result) {
        result.requestId = requestId;
        SendMessage(receiver, "OnPublicationReward", JSON.stringify(result));
      });
  },
  PB_Publication_RecordBest: function (score) {
    if (window.PolarityBrawlPublication) window.PolarityBrawlPublication.updateBestScore(score);
  },
  PB_Publication_SaveProfile: function (profilePointer) {
    return window.PolarityBrawlPublication &&
      window.PolarityBrawlPublication.updateProfile(UTF8ToString(profilePointer)) ? 1 : 0;
  },
  PB_Publication_ConsumeStrongerStart: function (runPointer) {
    return window.PolarityBrawlPublication &&
      window.PolarityBrawlPublication.consumeStrongerStart(UTF8ToString(runPointer)) ? 1 : 0;
  }
});
