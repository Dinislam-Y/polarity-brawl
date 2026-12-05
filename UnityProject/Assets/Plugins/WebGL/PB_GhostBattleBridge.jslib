mergeInto(LibraryManager.library, {
  $PBGhostSessionLibrary: {
    ensure: function () {
      if (window.PolarityBrawlGhostBattleBridge &&
          window.PolarityBrawlGhostBattleBridge.__schema === "polarity-brawl.ghost-session-bridge.v1")
        return window.PolarityBrawlGhostBattleBridge;

      var MAX_REQUEST_BYTES = 512 * 1024;
      var MAX_PAYLOAD_BYTES = 196 * 1024;
      var MAX_META_BYTES = 16 * 1024;
      var MAX_READY_BYTES = 8 * 1024 * 1024;
      var MAX_TRANSACTION_BYTES = 1024 * 1024;
      var MAX_EVENT_QUEUE = 256;
      var MAX_OPPONENTS = 10;
      var MOCK_SAMPLE_COUNT = 91;
      var MOCK_SAMPLE_INTERVAL_MS = 1000;

      var state = {
        receiver: "",
        sdk: null,
        sessions: null,
        eventSource: null,
        transactionHandler: null,
        finishHandler: null,
        generation: 0,
        activeRequestId: "",
        readySent: false,
        queuedEvents: [],
        mockTimers: [],
        mockCommits: [],
        mockBytes: 0,
        status: {
          schema: "polarity-brawl.ghost-session-status.v1",
          provider: "uninitialized",
          initialized: false,
          initCount: 0,
          commitCount: 0,
          pushCount: 0,
          fallbackReason: "",
          lastError: "",
          opponentCount: 0
        },
        statusSnapshot: null
      };

      // Serialize SDK mutations: an old asynchronous init/push cannot overwrite the next run.
      var sdkTail = Promise.resolve();
      function enqueueSdk(generation, invoke) {
        var operation = sdkTail.then(function () {
          if (generation !== state.generation) throw new Error("stale-session");
          return invoke();
        });
        sdkTail = operation.catch(function () {});
        return operation;
      }

      function cancel(receiver, requestId) {
        if (receiver === state.receiver && requestId === state.activeRequestId) {
          resetSession("");
          state.status.initialized = false;
          state.status.provider = "cancelled";
          publishStatus();
        }
      }

      function utf8Bytes(value) {
        var text = String(value == null ? "" : value);
        try {
          if (typeof TextEncoder !== "undefined") return new TextEncoder().encode(text).length;
        } catch (_) {
          // The conservative URI fallback below is available in older WebGL browsers.
        }
        try { return unescape(encodeURIComponent(text)).length; }
        catch (_) { return text.length * 4; }
      }

      function limitedText(value, maximumCharacters) {
        var text = String(value == null ? "" : value);
        return text.length <= maximumCharacters ? text : text.substring(0, maximumCharacters);
      }

      function publishStatus() {
        var snapshot = {
          schema: state.status.schema,
          provider: state.status.provider,
          initialized: state.status.initialized,
          initCount: state.status.initCount,
          commitCount: state.status.commitCount,
          pushCount: state.status.pushCount,
          fallbackReason: state.status.fallbackReason,
          lastError: state.status.lastError,
          opponentCount: state.status.opponentCount
        };
        try { Object.freeze(snapshot); } catch (_) {}
        state.statusSnapshot = snapshot;
        try {
          var descriptor = Object.getOwnPropertyDescriptor(window, "PB_GHOST_SESSION_STATUS");
          if (!descriptor || typeof descriptor.get !== "function")
            window.PB_GHOST_SESSION_STATUS = snapshot;
        } catch (_) {}
      }

      try {
        Object.defineProperty(window, "PB_GHOST_SESSION_STATUS", {
          configurable: true,
          enumerable: true,
          get: function () { return state.statusSnapshot; }
        });
      } catch (_) {
        window.PB_GHOST_SESSION_STATUS = state.statusSnapshot;
      }
      publishStatus();

      function sendRaw(method, json) {
        if (!state.receiver) return false;
        try {
          SendMessage(state.receiver, method, json);
          return true;
        } catch (_) {
          return false;
        }
      }

      function sendObject(method, value, maximumBytes) {
        var json;
        try { json = JSON.stringify(value); }
        catch (_) { return false; }
        if (utf8Bytes(json) > maximumBytes) return false;
        return sendRaw(method, json);
      }

      function operationName(value) {
        return value === "commit" || value === "push" ? value : "init";
      }

      function reportError(requestId, operation, code, message, recoverable) {
        var safeCode = limitedText(code || "bridge-error", 128);
        state.status.lastError = safeCode;
        publishStatus();
        sendObject("OnAsyncGhostBridgeError", {
          requestId: limitedText(requestId, 128),
          operation: operationName(operation),
          code: safeCode,
          message: limitedText(message || safeCode, 1024),
          recoverable: recoverable !== false
        }, 16 * 1024);
      }

      function parseEnvelope(text, operation) {
        if (!text || utf8Bytes(text) > MAX_REQUEST_BYTES) throw new Error(operation + "-request-too-large");
        var parsed = JSON.parse(text);
        if (!parsed || typeof parsed !== "object" || Array.isArray(parsed))
          throw new Error(operation + "-request-invalid");
        parsed.requestId = limitedText(parsed.requestId, 128);
        return parsed;
      }

      function parseObjectJson(text, maximumBytes, label) {
        if (typeof text !== "string" || utf8Bytes(text) > maximumBytes)
          throw new Error(label + "-too-large");
        var parsed = JSON.parse(text);
        if (!parsed || typeof parsed !== "object" || Array.isArray(parsed))
          throw new Error(label + "-must-be-object");
        return parsed;
      }

      function payloadJson(value) {
        var json = value === undefined ? "null" : JSON.stringify(value);
        if (typeof json !== "string") json = "null";
        if (utf8Bytes(json) > MAX_PAYLOAD_BYTES) throw new Error("incoming-payload-too-large");
        return json;
      }

      function metaJson(value) {
        var normalized = value && typeof value === "object" && !Array.isArray(value) ? value : {};
        var json = JSON.stringify(normalized);
        if (utf8Bytes(json) > MAX_META_BYTES) throw new Error("incoming-meta-too-large");
        return json;
      }

      function clampInteger(value, minimum, maximum, fallback) {
        var number = Number(value);
        if (!isFinite(number)) number = fallback;
        return Math.max(minimum, Math.min(maximum, Math.round(number)));
      }

      function resolveSdk() {
        var candidates = [window.PB_YSDK, window.ysdk, window.YSDK];
        var platform = window.PolarityBrawlPlatform;
        try {
          if (platform && typeof platform.getYsdk === "function") candidates.push(platform.getYsdk());
          if (platform && typeof platform.getYandexSdk === "function") candidates.push(platform.getYandexSdk());
          if (platform && typeof platform.getSdk === "function") candidates.push(platform.getSdk());
        } catch (_) {
          // The explicit globals remain available if a host accessor fails.
        }
        for (var index = 0; index < candidates.length; index++)
          if (candidates[index]) return candidates[index];
        return null;
      }

      function resolveSessions(sdk) {
        if (!sdk) return null;
        if (sdk.multiplayer && sdk.multiplayer.sessions) return sdk.multiplayer.sessions;
        if (sdk.multiplayerSessions) return sdk.multiplayerSessions;
        if (sdk.features && sdk.features.MultiplayerSessions) return sdk.features.MultiplayerSessions;
        return null;
      }

      function resolveMethod(target, names) {
        if (!target) return null;
        for (var index = 0; index < names.length; index++)
          if (typeof target[names[index]] === "function") return target[names[index]].bind(target);
        return null;
      }

      function clearMockTimers() {
        for (var index = 0; index < state.mockTimers.length; index++)
          window.clearTimeout(state.mockTimers[index]);
        state.mockTimers = [];
      }

      function detachSdkEvents() {
        var source = state.eventSource;
        var off = source && resolveMethod(source, ["off", "removeListener", "removeEventListener"]);
        if (off) {
          try {
            if (state.transactionHandler)
              off("multiplayer-sessions-transaction", state.transactionHandler);
            if (state.finishHandler)
              off("multiplayer-sessions-finish", state.finishHandler);
          } catch (_) {
            // A stale SDK listener is still generation-guarded below.
          }
        }
        state.eventSource = null;
        state.transactionHandler = null;
        state.finishHandler = null;
      }

      function resetSession(requestId) {
        state.generation += 1;
        state.activeRequestId = requestId;
        state.readySent = false;
        state.queuedEvents = [];
        state.mockCommits = [];
        state.mockBytes = 0;
        state.status.provider = "pending";
        state.status.initialized = false;
        state.status.fallbackReason = "";
        state.status.lastError = "";
        state.status.opponentCount = 0;
        publishStatus();
        clearMockTimers();
        detachSdkEvents();
        return state.generation;
      }

      function emitSessionEvent(method, value, maximumBytes) {
        if (!state.readySent) {
          if (state.queuedEvents.length >= MAX_EVENT_QUEUE) {
            reportError(state.activeRequestId, "init", "event-queue-overflow",
              "An early SDK event was dropped because the pre-ready queue is full.", true);
            return;
          }
          state.queuedEvents.push({ method: method, value: value, maximumBytes: maximumBytes });
          return;
        }
        if (!sendObject(method, value, maximumBytes))
          reportError(state.activeRequestId, "init", "event-send-failed",
            "A session event was invalid, oversized, or could not be delivered.", true);
      }

      function flushSessionEvents() {
        var queued = state.queuedEvents;
        state.queuedEvents = [];
        for (var index = 0; index < queued.length; index++)
          if (!sendObject(queued[index].method, queued[index].value, queued[index].maximumBytes))
            reportError(state.activeRequestId, "init", "event-send-failed",
              "A queued session event was invalid, oversized, or could not be delivered.", true);
      }

      function normalizeTransaction(transaction, fallbackId) {
        var source = transaction && typeof transaction === "object" ? transaction : {};
        return {
          id: limitedText(source.id == null ? fallbackId : source.id, 256),
          time: Math.max(0, Math.round(Number(source.time) || 0)),
          payloadJson: payloadJson(source.payload)
        };
      }

      function normalizeOpponent(opponent, opponentIndex) {
        var source = opponent && typeof opponent === "object" ? opponent : {};
        var player = source.player && typeof source.player === "object" ? source.player : {};
        var sourceTimeline = Array.isArray(source.timeline) ? source.timeline : [];
        var timeline = [];
        for (var index = 0; index < sourceTimeline.length; index++) {
          try {
            timeline.push(normalizeTransaction(sourceTimeline[index], String(index + 1)));
          } catch (error) {
            reportError(state.activeRequestId, "init", "incoming-payload-rejected",
              error && error.message ? error.message : "An opponent payload was rejected.", true);
          }
        }
        return {
          id: limitedText(source.id == null ? "opponent-" + (opponentIndex + 1) : source.id, 256),
          metaJson: metaJson(source.meta),
          player: {
            name: limitedText(player.name, 256),
            avatar: limitedText(player.avatar, 2048)
          },
          timeline: timeline
        };
      }

      function normalizeOpponents(value) {
        var source = Array.isArray(value) ? value : [];
        var count = Math.min(MAX_OPPONENTS, source.length);
        var opponents = [];
        for (var index = 0; index < count; index++) {
          try { opponents.push(normalizeOpponent(source[index], index)); }
          catch (error) {
            reportError(state.activeRequestId, "init", "incoming-opponent-rejected",
              error && error.message ? error.message : "An opponent session was rejected.", true);
          }
        }
        return opponents;
      }

      function sendReady(requestId, provider, isFallback, reason, opponents) {
        var envelope = {
          requestId: requestId,
          operation: "init",
          success: true,
          provider: provider,
          isFallback: !!isFallback,
          message: limitedText(reason, 1024),
          opponents: opponents
        };
        var json = JSON.stringify(envelope);
        while (utf8Bytes(json) > MAX_READY_BYTES && envelope.opponents.length > 0) {
          envelope.opponents.pop();
          json = JSON.stringify(envelope);
        }
        if (utf8Bytes(json) > MAX_READY_BYTES) {
          envelope.opponents = [];
          envelope.message = "ready-payload-truncated";
          json = JSON.stringify(envelope);
        }
        state.status.provider = provider;
        state.status.initialized = true;
        state.status.fallbackReason = isFallback ? limitedText(reason, 256) : "";
        state.status.opponentCount = envelope.opponents.length;
        publishStatus();
        sendRaw("OnAsyncGhostBridgeReady", json);
        state.readySent = true;
        flushSessionEvents();
      }

      function sendOperationCompleted(requestId, operation, provider, isFallback, message) {
        sendObject("OnAsyncGhostBridgeOperationCompleted", {
          requestId: requestId,
          operation: operation,
          success: provider === "yandex" || provider === "local-mock",
          provider: provider,
          isFallback: !!isFallback,
          message: limitedText(message, 1024),
          opponents: []
        }, 16 * 1024);
      }

      function unpackTransactionEvent(first, second) {
        var source = first && first.detail ? first.detail : first;
        if (source && typeof source === "object" && !Array.isArray(source)) {
          return {
            opponentId: source.opponentId == null ? source.id : source.opponentId,
            transactions: Array.isArray(source.transactions) ? source.transactions : []
          };
        }
        return {
          opponentId: first,
          transactions: Array.isArray(second) ? second : []
        };
      }

      function emitTransactions(opponentId, sourceTransactions) {
        var normalized = [];
        var estimatedBytes = 0;
        for (var index = 0; index < sourceTransactions.length; index++) {
          try {
            var transaction = normalizeTransaction(sourceTransactions[index], String(index + 1));
            var transactionBytes = utf8Bytes(transaction.payloadJson) + 128;
            if (transactionBytes > MAX_TRANSACTION_BYTES) throw new Error("transaction-too-large");
            if (normalized.length > 0 && estimatedBytes + transactionBytes > MAX_TRANSACTION_BYTES / 2) {
              emitSessionEvent("OnAsyncGhostBridgeTransaction", {
                requestId: state.activeRequestId,
                opponentId: limitedText(opponentId, 256),
                transactions: normalized
              }, MAX_TRANSACTION_BYTES);
              normalized = [];
              estimatedBytes = 0;
            }
            normalized.push(transaction);
            estimatedBytes += transactionBytes;
          } catch (error) {
            reportError(state.activeRequestId, "init", "incoming-transaction-rejected",
              error && error.message ? error.message : "An incoming transaction was rejected.", true);
          }
        }
        if (normalized.length > 0)
          emitSessionEvent("OnAsyncGhostBridgeTransaction", {
            requestId: state.activeRequestId,
            opponentId: limitedText(opponentId, 256),
            transactions: normalized
          }, MAX_TRANSACTION_BYTES);
      }

      function unpackFinishEvent(value) {
        var source = value && value.detail ? value.detail : value;
        if (source && typeof source === "object")
          return source.opponentId == null ? source.id : source.opponentId;
        return source;
      }

      function subscribeSdkEvents(sdk, sessions, generation) {
        var source = sdk && resolveMethod(sdk, ["on", "addListener", "addEventListener"]) ? sdk : sessions;
        var on = source && resolveMethod(source, ["on", "addListener", "addEventListener"]);
        if (!on) {
          reportError(state.activeRequestId, "init", "sdk-events-unavailable",
            "The sessions API does not expose event subscription; returned timelines remain available.", true);
          return;
        }
        state.eventSource = source;
        state.transactionHandler = function (first, second) {
          if (generation !== state.generation) return;
          var event = unpackTransactionEvent(first, second);
          emitTransactions(event.opponentId, event.transactions);
        };
        state.finishHandler = function (value) {
          if (generation !== state.generation) return;
          emitSessionEvent("OnAsyncGhostBridgeFinish", {
            requestId: state.activeRequestId,
            opponentId: limitedText(unpackFinishEvent(value), 256)
          }, 16 * 1024);
        };
        try {
          on("multiplayer-sessions-transaction", state.transactionHandler);
          on("multiplayer-sessions-finish", state.finishHandler);
        } catch (error) {
          reportError(state.activeRequestId, "init", "sdk-event-subscribe-failed",
            error && error.message ? error.message : "SDK event subscription failed.", true);
        }
      }

      function createMockOpponents(request) {
        var count = clampInteger(request.count, 0, MAX_OPPONENTS, 2);
        var seed = clampInteger(request.mockSeed, -1000000, 1000000, 173);
        var opponents = [];
        for (var opponentIndex = 0; opponentIndex < count; opponentIndex++) {
          var timeline = [];
          var finalScore = 0;
          for (var sampleIndex = 0; sampleIndex < MOCK_SAMPLE_COUNT; sampleIndex++) {
            var time = sampleIndex * MOCK_SAMPLE_INTERVAL_MS;
            var phase = (seed % 997) * 0.001 + opponentIndex * 1.71 + sampleIndex * 0.24;
            finalScore = sampleIndex * (14 + opponentIndex * 3);
            timeline.push({
              id: "mock-" + (opponentIndex + 1) + "-" + (sampleIndex + 1),
              time: time,
              payloadJson: JSON.stringify({
                v: 1,
                t: time,
                x: Number((Math.sin(phase) * (6.5 + opponentIndex)).toFixed(3)),
                z: Number((Math.cos(phase * 0.83) * (5.5 + opponentIndex * 0.75)).toFixed(3)),
                size: Number((1.1 + sampleIndex * 0.025 + opponentIndex * 0.08).toFixed(3)),
                score: finalScore,
                turbo: sampleIndex % (7 + opponentIndex) === 0
              })
            });
          }
          opponents.push({
            id: "mock-opponent-" + (opponentIndex + 1),
            metaJson: JSON.stringify({ meta1: finalScore, meta2: 1 }),
            player: { name: "Mock Rival " + (opponentIndex + 1), avatar: "" },
            timeline: timeline
          });
        }
        return opponents;
      }

      function scheduleMockEvents(requestId, opponents, generation) {
        clearMockTimers();
        for (var opponentIndex = 0; opponentIndex < opponents.length; opponentIndex++) {
          (function (opponent) {
            for (var timelineIndex = 0; timelineIndex < opponent.timeline.length; timelineIndex++) {
              (function (entry) {
                var timer = window.setTimeout(function () {
                  if (generation !== state.generation) return;
                  emitSessionEvent("OnAsyncGhostBridgeTransaction", {
                    requestId: requestId,
                    opponentId: opponent.id,
                    transactions: [entry]
                  }, MAX_TRANSACTION_BYTES);
                }, Math.max(0, entry.time));
                state.mockTimers.push(timer);
              })(opponent.timeline[timelineIndex]);
            }
            var finishTime = opponent.timeline.length > 0
              ? opponent.timeline[opponent.timeline.length - 1].time + 1
              : 0;
            var finishTimer = window.setTimeout(function () {
              if (generation !== state.generation) return;
              emitSessionEvent("OnAsyncGhostBridgeFinish", {
                requestId: requestId,
                opponentId: opponent.id
              }, 16 * 1024);
            }, finishTime);
            state.mockTimers.push(finishTimer);
          })(opponents[opponentIndex]);
        }
      }

      function startMock(request, generation, reason) {
        if (generation !== state.generation) return;
        state.generation += 1;
        var mockGeneration = state.generation;
        detachSdkEvents();
        state.queuedEvents = [];
        var opponents = createMockOpponents(request);
        sendReady(request.requestId, "local-mock", true, reason, opponents);
        if (request.isEventBased !== false)
          scheduleMockEvents(request.requestId, opponents, mockGeneration);
      }

      function settleOperation(result, timeoutMs, onSuccess, onFailure) {
        if (!result || typeof result.then !== "function") {
          onSuccess();
          return;
        }
        var settled = false;
        var timer = window.setTimeout(function () {
          if (settled) return;
          settled = true;
          onFailure(new Error("operation-timeout"));
        }, clampInteger(timeoutMs, 500, 120000, 7500));
        Promise.resolve(result).then(function () {
          if (settled) return;
          settled = true;
          window.clearTimeout(timer);
          onSuccess();
        }).catch(function (error) {
          if (settled) return;
          settled = true;
          window.clearTimeout(timer);
          onFailure(error);
        });
      }

      function init(receiver, requestText) {
        state.receiver = limitedText(receiver, 256);
        state.status.initCount += 1;
        publishStatus();
        var request;
        try { request = parseEnvelope(requestText, "init"); }
        catch (error) {
          reportError("", "init", "invalid-init-request", error && error.message, true);
          return;
        }
        request.count = clampInteger(request.count, 0, MAX_OPPONENTS, 3);
        request.maxOpponentTurnTime = clampInteger(request.maxOpponentTurnTime, 0, 120000, 200);
        request.timeoutMs = clampInteger(request.timeoutMs, 500, 120000, 7500);
        request.isEventBased = request.isEventBased !== false;
        var generation = resetSession(request.requestId);

        if (request.forceLocalMock) {
          startMock(request, generation, "forced-local-mock");
          return;
        }

        var sdk = resolveSdk();
        var sessions = resolveSessions(sdk);
        var initMethod = resolveMethod(sessions, ["init", "initialize"]);
        if (!sdk || !sessions || !initMethod) {
          reportError(request.requestId, "init", "sdk-sessions-unavailable",
            "Yandex multiplayer sessions are unavailable; deterministic local mock is active.", true);
          startMock(request, generation, "sdk-sessions-unavailable");
          return;
        }

        state.sdk = sdk;
        state.sessions = sessions;
        if (request.isEventBased) subscribeSdkEvents(sdk, sessions, generation);
        var meta;
        try { meta = parseObjectJson(request.metaJson, MAX_META_BYTES, "init-meta"); }
        catch (error) {
          reportError(request.requestId, "init", "invalid-init-meta", error && error.message, true);
          startMock(request, generation, "invalid-init-meta");
          return;
        }

        var options = {
          count: request.count,
          isEventBased: request.isEventBased,
          meta: meta
        };
        if (request.maxOpponentTurnTime > 0) options.maxOpponentTurnTime = request.maxOpponentTurnTime;
        var result;
        try { result = enqueueSdk(generation, function () { return initMethod(options); }); }
        catch (error) {
          reportError(request.requestId, "init", "sdk-init-threw", error && error.message, true);
          startMock(request, generation, "sdk-init-threw");
          return;
        }

        var settled = false;
        var timeout = window.setTimeout(function () {
          if (settled || generation !== state.generation) return;
          settled = true;
          reportError(request.requestId, "init", "sdk-init-timeout",
            "Yandex multiplayer initialization timed out; deterministic local mock is active.", true);
          startMock(request, generation, "sdk-init-timeout");
        }, request.timeoutMs);
        Promise.resolve(result).then(function (opponents) {
          if (settled || generation !== state.generation) return;
          settled = true;
          window.clearTimeout(timeout);
          sendReady(request.requestId, "yandex", false, "", normalizeOpponents(opponents));
        }).catch(function (error) {
          if (settled || generation !== state.generation) return;
          settled = true;
          window.clearTimeout(timeout);
          reportError(request.requestId, "init", "sdk-init-rejected", error && error.message, true);
          startMock(request, generation, "sdk-init-rejected");
        });
      }

      function commit(receiver, requestText) {
        state.receiver = limitedText(receiver, 256);
        state.status.commitCount += 1;
        publishStatus();
        var request;
        try { request = parseEnvelope(requestText, "commit"); }
        catch (error) {
          reportError("", "commit", "invalid-commit-request", error && error.message, true);
          return;
        }
        var generation = state.generation;
        if (request.sessionRequestId && request.sessionRequestId !== state.activeRequestId) {
          sendOperationCompleted(request.requestId, "commit", "local-noop", true, "stale-session");
          return;
        }
        var payload;
        try { payload = parseObjectJson(request.payloadJson, MAX_PAYLOAD_BYTES, "commit-payload"); }
        catch (error) {
          reportError(request.requestId, "commit", "invalid-commit-payload", error && error.message, true);
          sendOperationCompleted(request.requestId, "commit", "local-noop", true, "invalid-commit-payload");
          return;
        }

        var sessions = resolveSessions(resolveSdk()) || state.sessions;
        var commitMethod = resolveMethod(sessions, ["commit", "addTransaction", "saveTransaction"]);
        if (!commitMethod || state.status.provider !== "yandex") {
          state.mockCommits.push(payload);
          state.mockBytes += utf8Bytes(request.payloadJson);
          sendOperationCompleted(request.requestId, "commit", "local-mock", true, "stored-in-memory");
          return;
        }

        var result;
        try { result = enqueueSdk(generation, function () { return commitMethod(payload); }); }
        catch (error) {
          reportError(request.requestId, "commit", "sdk-commit-threw", error && error.message, true);
          sendOperationCompleted(request.requestId, "commit", "local-noop", true, "sdk-commit-threw");
          return;
        }
        settleOperation(result, request.timeoutMs, function () {
          if (generation !== state.generation) return;
          sendOperationCompleted(request.requestId, "commit", "yandex", false, "");
        }, function (error) {
          if (generation !== state.generation) return;
          reportError(request.requestId, "commit", "sdk-commit-failed", error && error.message, true);
          sendOperationCompleted(request.requestId, "commit", "local-noop", true, "sdk-commit-failed");
        });
      }

      function push(receiver, requestText) {
        state.receiver = limitedText(receiver, 256);
        state.status.pushCount += 1;
        publishStatus();
        var request;
        try { request = parseEnvelope(requestText, "push"); }
        catch (error) {
          reportError("", "push", "invalid-push-request", error && error.message, true);
          return;
        }
        var generation = state.generation;
        if (request.sessionRequestId && request.sessionRequestId !== state.activeRequestId) {
          sendOperationCompleted(request.requestId, "push", "local-noop", true, "stale-session");
          return;
        }
        var meta;
        try { meta = parseObjectJson(request.metaJson, MAX_META_BYTES, "push-meta"); }
        catch (error) {
          reportError(request.requestId, "push", "invalid-push-meta", error && error.message, true);
          sendOperationCompleted(request.requestId, "push", "local-noop", true, "invalid-push-meta");
          return;
        }

        var sessions = resolveSessions(resolveSdk()) || state.sessions;
        var pushMethod = resolveMethod(sessions, ["push", "finish", "save"]);
        if (!pushMethod || state.status.provider !== "yandex") {
          sendOperationCompleted(request.requestId, "push", "local-mock", true, "stored-in-memory");
          return;
        }

        var result;
        try { result = enqueueSdk(generation, function () { return pushMethod(meta); }); }
        catch (error) {
          reportError(request.requestId, "push", "sdk-push-threw", error && error.message, true);
          sendOperationCompleted(request.requestId, "push", "local-noop", true, "sdk-push-threw");
          return;
        }
        settleOperation(result, request.timeoutMs, function () {
          if (generation !== state.generation) return;
          sendOperationCompleted(request.requestId, "push", "yandex", false, "");
        }, function (error) {
          if (generation !== state.generation) return;
          reportError(request.requestId, "push", "sdk-push-failed", error && error.message, true);
          sendOperationCompleted(request.requestId, "push", "local-noop", true, "sdk-push-failed");
        });
      }

      var bridge = {
        __schema: "polarity-brawl.ghost-session-bridge.v1",
        init: init,
        cancel: cancel,
        commit: commit,
        push: push
      };
      window.PolarityBrawlGhostBattleBridge = bridge;
      return bridge;
    }
  },

  PB_GhostBattle_Cancel__deps: ["$PBGhostSessionLibrary"],
  PB_GhostBattle_Cancel: function (receiverPointer, requestPointer) {
    PBGhostSessionLibrary.ensure().cancel(UTF8ToString(receiverPointer), UTF8ToString(requestPointer));
  },

  PB_GhostBattle_Init__deps: ["$PBGhostSessionLibrary"],
  PB_GhostBattle_Init: function (receiverPointer, requestPointer) {
    var receiver = UTF8ToString(receiverPointer);
    var request = UTF8ToString(requestPointer);
    try { PBGhostSessionLibrary.ensure().init(receiver, request); }
    catch (_) {
      try {
        SendMessage(receiver, "OnAsyncGhostBridgeError", JSON.stringify({
          requestId: "", operation: "init", code: "bridge-init-failed",
          message: "The WebGL ghost bridge failed before initialization.", recoverable: true
        }));
      } catch (_) {}
    }
  },

  PB_GhostBattle_Commit__deps: ["$PBGhostSessionLibrary"],
  PB_GhostBattle_Commit: function (receiverPointer, requestPointer) {
    var receiver = UTF8ToString(receiverPointer);
    var request = UTF8ToString(requestPointer);
    try { PBGhostSessionLibrary.ensure().commit(receiver, request); }
    catch (_) {
      try {
        SendMessage(receiver, "OnAsyncGhostBridgeError", JSON.stringify({
          requestId: "", operation: "commit", code: "bridge-commit-failed",
          message: "The WebGL ghost bridge failed before commit.", recoverable: true
        }));
      } catch (_) {}
    }
  },

  PB_GhostBattle_Push__deps: ["$PBGhostSessionLibrary"],
  PB_GhostBattle_Push: function (receiverPointer, requestPointer) {
    var receiver = UTF8ToString(receiverPointer);
    var request = UTF8ToString(requestPointer);
    try { PBGhostSessionLibrary.ensure().push(receiver, request); }
    catch (_) {
      try {
        SendMessage(receiver, "OnAsyncGhostBridgeError", JSON.stringify({
          requestId: "", operation: "push", code: "bridge-push-failed",
          message: "The WebGL ghost bridge failed before push.", recoverable: true
        }));
      } catch (_) {}
    }
  }
});
