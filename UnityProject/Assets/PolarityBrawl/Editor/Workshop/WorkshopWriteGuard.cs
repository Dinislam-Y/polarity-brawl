using System;
using UnityEditor;

namespace PolarityBrawl.Workshop.Editor
{
    /// <summary>
    /// Neutral write gate shared by the Workshop bridges while a higher-level
    /// M6B handoff owns the M6A backend. The durable handoff marker lives in
    /// SessionState, so it stays fail-closed across a domain reload. Only the
    /// M6B coordinator engages or releases the marker, and only an M6A call
    /// wrapped in <see cref="BackendWriteScope"/> counts as an authorized
    /// writer. Legacy saves, draft autosaves, trials and animation preview
    /// must hold while the marker is engaged. This type cannot see the M6B
    /// coordinator — the dependency direction stays one-way. The whole surface
    /// is internal: Workshop bridges call it inside this assembly, and only the
    /// M6B assembly reaches it through a single InternalsVisibleTo grant, so no
    /// other code can engage/release the marker or open a writer scope.
    /// </summary>
    internal static class WorkshopWriteGuard
    {
        const string HandoffKey = "PolarityBrawl.Workshop.M6BHandoff.v1";
        static int backendWriteDepth;

        /// <summary>Durable marker: an M6B operation owns the write boundary.</summary>
        internal static bool IsHandoffActive =>
            !string.IsNullOrEmpty(SessionState.GetString(HandoffKey, ""));

        /// <summary>True only inside an active <see cref="BackendWriteScope"/>.</summary>
        internal static bool IsBackendWriteAuthorized => backendWriteDepth > 0;

        /// <summary>Engage the marker for one operation.</summary>
        internal static void EngageHandoff(string operationId) =>
            SessionState.SetString(HandoffKey,
                string.IsNullOrEmpty(operationId) ? "m6b" : operationId);

        /// <summary>
        /// Release the marker only when it still names this operation. A stale
        /// marker bound to another operationId stays engaged and fails closed.
        /// </summary>
        internal static void ReleaseHandoff(string operationId)
        {
            string current = SessionState.GetString(HandoffKey, "");
            if (string.IsNullOrEmpty(current) ||
                string.Equals(current, operationId ?? "", StringComparison.Ordinal))
                SessionState.EraseString(HandoffKey);
        }

        /// <summary>
        /// Marks the wrapped M6A dispatch/submit/resume as the single permitted
        /// writer during the handoff. Runtime-only: a domain reload resets the
        /// depth, which fails closed. Re-entrant scopes are rejected outright —
        /// the dispatcher must not nest writer calls.
        /// </summary>
        internal static IDisposable BackendWriteScope()
        {
            if (backendWriteDepth > 0)
                throw new InvalidOperationException(
                    "Nested authorized M6A writer scope is not allowed.");
            backendWriteDepth++;
            return new Scope();
        }

        sealed class Scope : IDisposable
        {
            bool disposed;
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                backendWriteDepth--;
            }
        }
    }
}
