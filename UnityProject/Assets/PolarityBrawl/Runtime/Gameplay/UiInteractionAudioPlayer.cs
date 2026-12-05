using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class UiInteractionAudioPlayer : MonoBehaviour
    {
        [SerializeField] private AudioClip clickClip;
        [SerializeField, Range(0f, 1f)] private float volumeScale = 0.35f;
        [SerializeField, Min(0f)] private float retriggerGuardSeconds = 0.04f;

        private readonly List<Button> boundButtons = new List<Button>();
        private AudioSource audioSource;
        private float lastPlayedAt = float.NegativeInfinity;

        public AudioClip ClickClip => clickClip;
        public int BoundButtonCount => boundButtons.Count;

        private void Awake()
        {
            ConfigureAudioSource();
            BindSavedButtons();
        }

        private void OnDestroy()
        {
            UnbindButtons();
        }

        public void PlayClick()
        {
            // WebGL decodes imported clips asynchronously. Let AudioSource queue playback while loading.
            if (clickClip == null || audioSource == null) return;
            var now = Time.unscaledTime;
            if (now - lastPlayedAt < retriggerGuardSeconds) return;
            lastPlayedAt = now;
            audioSource.Stop();
            audioSource.Play();
        }

        public void ValidateOrThrow()
        {
            if (clickClip == null)
                throw new InvalidOperationException("Gameplay HUD UI click AudioClip is not assigned.");
            // WebGL clip metadata is backed by asynchronously decoded browser audio. Any duration/sample
            // query during startup can emit a false warning, so payload integrity stays an Editor check.
#if UNITY_EDITOR
            if (clickClip.samples <= 0 || clickClip.channels <= 0)
                throw new InvalidOperationException("Gameplay HUD UI click AudioClip is empty.");
#endif
            if (GetComponentsInChildren<Button>(true).Length == 0)
                throw new InvalidOperationException("Gameplay HUD UI click player has no saved buttons to bind.");
        }

        private void ConfigureAudioSource()
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.loop = false;
            audioSource.clip = clickClip;
            audioSource.volume = volumeScale;
            audioSource.pitch = 1f;
            audioSource.spatialBlend = 0f;
            audioSource.dopplerLevel = 0f;
            audioSource.ignoreListenerPause = true;
        }

        private void BindSavedButtons()
        {
            UnbindButtons();
            foreach (var button in GetComponentsInChildren<Button>(true))
            {
                if (button == null) continue;
                if (button.GetComponentInParent<HomeSurfaceView>(true) != null ||
                    button.GetComponentInParent<FriendlyPauseMenuController>(true) != null)
                    continue;
                button.onClick.AddListener(PlayClick);
                boundButtons.Add(button);
            }
        }

        private void UnbindButtons()
        {
            foreach (var button in boundButtons)
                if (button != null) button.onClick.RemoveListener(PlayClick);
            boundButtons.Clear();
        }
    }
}
