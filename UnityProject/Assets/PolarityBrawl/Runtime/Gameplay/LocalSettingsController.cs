using System;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    public sealed class LocalSettingsController : MonoBehaviour
    {
        private const float VolumePersistDelaySeconds = 0.35f;

        private LocalSettingsService service;
        private bool volumePersistPending;
        private float volumePersistDeadline;

        public event Action<LocalSettingsSnapshot> Changed;

        public LocalSettingsSnapshot Current
        {
            get
            {
                EnsureInitialized(Application.isPlaying);
                return service.Current;
            }
        }

        public LocalSettingsLoadStatus LoadStatus => service?.LoadStatus ?? LocalSettingsLoadStatus.NotLoaded;
        public bool StorageAvailable => service?.StorageAvailable ?? true;
        public int Revision => service?.Revision ?? 0;
        public int PersistCount => service?.PersistCount ?? 0;
        public int AppliedQualityLevel { get; private set; } = -1;

        private void Awake()
        {
            EnsureInitialized(true);
            Apply(service.Current);
        }

        private void Update()
        {
            if (volumePersistPending && Time.unscaledTime >= volumePersistDeadline)
                FlushPendingVolume();
        }

        private void OnDisable()
        {
            FlushPendingVolume();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) FlushPendingVolume();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) FlushPendingVolume();
        }

        public void SetMasterVolume(float value)
        {
            EnsureInitialized(Application.isPlaying);
            var previousRevision = service.Revision;
            Publish(service.SetMasterVolume(value, false));
            if (!Application.isPlaying || service.Revision == previousRevision) return;
            volumePersistPending = true;
            volumePersistDeadline = Time.unscaledTime + VolumePersistDelaySeconds;
        }

        public void SetMuted(bool muted)
        {
            EnsureInitialized(Application.isPlaying);
            var previousRevision = service.Revision;
            Publish(service.SetMuted(muted));
            ResolvePendingAfterImmediateOperation(previousRevision);
        }

        public void ToggleMuted()
        {
            EnsureInitialized(Application.isPlaying);
            var previousRevision = service.Revision;
            Publish(service.ToggleMuted());
            ResolvePendingAfterImmediateOperation(previousRevision);
        }

        public void SetQualityProfile(RuntimeQualityProfile profile)
        {
            EnsureInitialized(Application.isPlaying);
            var previousRevision = service.Revision;
            Publish(service.SetQualityProfile(profile));
            ResolvePendingAfterImmediateOperation(previousRevision);
        }

        public void CycleQualityProfile()
        {
            EnsureInitialized(Application.isPlaying);
            var previousRevision = service.Revision;
            Publish(service.CycleQualityProfile());
            ResolvePendingAfterImmediateOperation(previousRevision);
        }

        public void ValidateOrThrow()
        {
            var names = QualitySettings.names;
            var performance = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Performance, names);
            var balanced = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Balanced, names);
            var quality = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Quality, names);
            if (names.Length == 0 || performance < 0 || balanced < 0 || quality < 0 ||
                performance >= names.Length || balanced >= names.Length || quality >= names.Length ||
                !(performance < balanced && balanced < quality))
                throw new InvalidOperationException(
                    "Runtime quality profiles must resolve to three ordered saved QualitySettings levels.");
        }

        private void EnsureInitialized(bool useStorage)
        {
            if (service != null) return;
            service = new LocalSettingsService(new PlayerPrefsLocalSettingsStore());
            if (useStorage) service.Load();
            else service.UsePreviewDefaults();
        }

        private void Publish(LocalSettingsSnapshot snapshot)
        {
            Apply(snapshot);
            Changed?.Invoke(snapshot);
        }

        private void FlushPendingVolume()
        {
            if (!volumePersistPending || service == null) return;
            volumePersistPending = false;
            service.PersistCurrent();
        }

        private void ResolvePendingAfterImmediateOperation(int previousRevision)
        {
            if (!volumePersistPending) return;
            if (service.Revision == previousRevision)
                FlushPendingVolume();
            else
                volumePersistPending = false;
        }

        private void Apply(LocalSettingsSnapshot snapshot)
        {
            if (!Application.isPlaying) return;
            AudioListener.volume = snapshot.Muted ? 0f : snapshot.MasterVolume;
            var targetQuality = RuntimeQualityProfileMap.Resolve(snapshot.QualityProfile, QualitySettings.names);
            if (targetQuality >= 0 && targetQuality != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(targetQuality, true);
            AppliedQualityLevel = targetQuality;
        }
    }
}
