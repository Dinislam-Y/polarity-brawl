using System;
using System.Collections;
using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public sealed class FirstMatchTutorialPresentation : MonoBehaviour
    {
        public const string CompletionKey = "PolarityBrawl.Tutorial.DragAbsorbGrow.v1";
        [SerializeField] private Canvas canvas;
        [SerializeField] private RectTransform viewRoot;
        [SerializeField] private UnityEngine.UI.Image background, card, hole, house, hand, trajectory;
        [SerializeField] private UnityEngine.UI.Image stepMove, stepAbsorb, stepGrow, stepHole;
        [SerializeField] private UnityEngine.UI.Image arrowOne, arrowTwo;
        [SerializeField] private UnityEngine.UI.Button start;
        [SerializeField] private TMP_Text title, startLabel;
        private GameplayHudPresenter hud;
        private Action completed;
        private bool closing;
        private float animationTime;
        public static bool Completed => PlayerProfileService.Profile.tutorialCompleted;
        public bool Visible => viewRoot != null && viewRoot.gameObject.activeSelf;
        public float AnimationTime => animationTime;

        public void Bind(GameplayHudPresenter presenter)
        {
            hud = presenter;
            start.onClick.RemoveListener(BeginDismiss);
            start.onClick.AddListener(BeginDismiss);
            Hide();
        }

        public void Show(Action onCompleted)
        {
            completed = onCompleted;
            animationTime = 0;
            closing = false;
            viewRoot.gameObject.SetActive(true);
            canvas.enabled = true;
            start.interactable = true;
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            Layout();
        }

        public void Hide()
        {
            StopAllCoroutines();
            completed = null;
            closing = false;
            if (viewRoot != null) viewRoot.gameObject.SetActive(false);
            if (canvas != null) canvas.enabled = false;
        }

        private void Update()
        {
            if (!Visible) return;
            if (!closing && Application.isFocused && (hud?.BoundSession == null || !hud.BoundSession.PlatformSuspended))
                animationTime += Time.unscaledDeltaTime;
            Layout();
            if (!closing && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space)))
                BeginDismiss();
        }

        private void BeginDismiss()
        {
            if (!Visible || closing || !Application.isFocused) return;
            closing = true;
            start.interactable = false;
            StartCoroutine(DismissAfterRelease());
        }

        private IEnumerator DismissAfterRelease()
        {
            while (Input.GetMouseButton(0) || Input.touchCount > 0 || Input.GetKey(KeyCode.Space) ||
                   Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter) || !Application.isFocused)
                yield return null;
            yield return null;
            if (!Visible) yield break;
            PlayerProfileService.CompleteTutorial();
            var callback = completed;
            Hide();
            callback?.Invoke();
        }

        private void Layout()
        {
            var size = EntryScreenLayout.Prepare(canvas, viewRoot);
            var area = EntryScreenLayout.SafeArea(size);
            var desktop = size.x > size.y;
            var tablet = !desktop && size.x >= 700;
            var russian = hud?.UiLocalization != null && hud.UiLocalization.ActiveLocale.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
            EntryScreenLayout.Cover(background, size);
            EntryScreenLayout.Place((RectTransform)start.transform, 0, 0, size.x, size.y);
            var width = area.width * (desktop ? .38f : tablet ? .72f : .84f);
            var height = area.height * (desktop ? .41f : tablet ? .33f : .26f);
            var top = area.y + area.height * (desktop ? .55f : tablet ? .63f : .70f);
            height = Mathf.Min(Mathf.Max(height, desktop ? 240 : tablet ? 340 : 205), area.height - 24);
            top = Mathf.Min(top, area.yMax - height - 12);
            EntryScreenLayout.Place(card.rectTransform, area.center.x - width / 2, top, width, height);
            var font = desktop ? 32f : tablet ? 40f : 23f;
            EntryScreenLayout.Place(title.rectTransform, width * .06f, height * .05f, width * .88f, height * .26f);
            EntryScreenLayout.Place(startLabel.rectTransform, width * .04f, height * .77f, width * .92f, height * .21f);
            EntryScreenLayout.Label(title, russian ? "Перетаскивай,\nпоглощай и расти!" : "Drag, absorb and grow!", font, EntryScreenLayout.Ink, true);
            EntryScreenLayout.Label(startLabel, russian ? (desktop ? "Нажми, чтобы начать" : "Коснись, чтобы начать") :
                desktop ? "Click to start" : "Tap to start", font * .78f, EntryScreenLayout.MutedInk, true);
            var iconsY = height * .34f;
            var iconSize = Mathf.Min(width * .23f, height * .4f);
            EntryScreenLayout.Place(stepMove.rectTransform, width * .065f, iconsY, iconSize, iconSize);
            EntryScreenLayout.Place(stepAbsorb.rectTransform, width * .39f, iconsY, iconSize, iconSize);
            EntryScreenLayout.Place(stepHole.rectTransform, width * .365f, iconsY + iconSize * .40f, iconSize * 1.2f, iconSize * .67f);
            EntryScreenLayout.Place(stepGrow.rectTransform, width * .70f, iconsY - iconSize * .1f, iconSize, iconSize * 1.2f);
            PlaceArrow(arrowOne, width * .32f, iconsY + iconSize * .53f, width * .065f);
            PlaceArrow(arrowTwo, width * .65f, iconsY + iconSize * .53f, width * .065f);
            var phase = (animationTime % 3.6f) / 3.6f;
            var travel = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.08f, .58f, phase));
            var growth = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.78f, .92f, phase));
            var heroWidth = area.width * (desktop ? .29f : tablet ? .53f : .57f) * Mathf.Lerp(1, 1.12f, growth);
            var heroY = area.y + area.height * (desktop ? .24f : tablet ? .35f : .49f);
            var heroX = area.center.x - heroWidth / 2 + Mathf.Lerp(heroWidth * .22f, 0, travel);
            var heroHeight = heroWidth * hole.sprite.rect.height / hole.sprite.rect.width;
            heroY = Mathf.Min(heroY, top - heroHeight - heroWidth * .15f);
            EntryScreenLayout.Place(hole.rectTransform, heroX, heroY, heroWidth, heroHeight);
            var targetSize = heroWidth * .42f;
            var sink = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.60f, .78f, phase));
            var targetScale = Mathf.Lerp(1, .08f, sink);
            house.color = new Color(1, 1, 1, 1 - sink);
            EntryScreenLayout.Place(house.rectTransform, area.center.x - targetSize * targetScale / 2,
                heroY - targetSize * .48f + sink * targetSize * .75f, targetSize * targetScale, targetSize * targetScale);
            EntryScreenLayout.Place(trajectory.rectTransform, area.center.x - heroWidth * .26f, heroY + heroHeight * .13f,
                heroWidth * .37f, heroHeight * .77f);
            trajectory.color = new Color(1, 1, 1, phase < .7f ? 1 : 1 - Mathf.InverseLerp(.7f, .95f, phase));
            var handSize = heroWidth * .52f;
            EntryScreenLayout.Place(hand.rectTransform, heroX + heroWidth * .52f,
                heroY + heroHeight * .53f, handSize, handSize * 1.2f);
            hand.color = new Color(1, 1, 1, phase < .84f ? 1 : 1 - Mathf.InverseLerp(.84f, 1, phase));
        }

        private static void PlaceArrow(UnityEngine.UI.Image image, float x, float y, float size)
        {
            EntryScreenLayout.Place(image.rectTransform, x, y, size, size * 1.15f);
            image.rectTransform.pivot = new Vector2(.5f, .5f);
            image.rectTransform.localRotation = Quaternion.Euler(0, 0, -90);
        }
    }
}
