using CairnMultiplayerMod.Internal.Game;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// The controller radial menu: a ring of slate sectors, one pictogram each, the aimed sector
/// filled in cream and its name in the hub. Built once, then only shown, hidden and restyled.
/// </summary>
internal sealed class SketchRadialMenu
{
    // Reference pixels on the 1080-high canvas.
    private const float OuterRadius = 300f;
    private const float InnerRadius = 150f;
    private const float HubRadius = 110f;
    private const float IconSize = 72f;
    private const float PointerDistance = 126f;
    private const float HintOffset = 360f;
    private const float StrokeWidth = 2f;
    /// <summary>Half the empty space left between two sectors, in degrees.</summary>
    private const float SectorGapDegrees = 3.5f;
    private const float FadeSpeed = 14f;
    private const int SectorTextureSize = 512;
    private const int HubTextureSize = 256;
    private const float LabelFontSize = 30f;
    private const float PromptFontSize = 20f;

    private const string AimPrompt = "Aim with the right stick";
    private const string ReleasePrompt = "Release to choose";

    private static readonly Color Backdrop = new(0.086f, 0.11f, 0.14f, 0.5f);
    private static readonly Color Slate = new(0.13f, 0.16f, 0.2f, 0.92f);
    private static readonly Color HubFill = new(0.086f, 0.11f, 0.14f, 0.85f);
    private static readonly Color Chalk = new(0.957f, 0.945f, 0.886f, 1f);
    private static readonly Color FaintChalk = new(0.957f, 0.945f, 0.886f, 0.45f);
    private static readonly Color IdleIcon = new(0.957f, 0.945f, 0.886f, 0.85f);
    private static readonly Color Ink = new(0.17f, 0.165f, 0.15f, 1f);

    private sealed class Sector
    {
        internal Image Fill;
        internal Image Outline;
        internal Image Icon;
        internal string Label;
    }

    private GameObject _canvasGo;
    private Canvas _canvas;
    private CanvasGroup _group;
    private Sector[] _sectors;
    private RectTransform _pointer;
    private TextMeshProUGUI _hubLabel;
    private TextMeshProUGUI _hint;
    private int _shownSelection = int.MinValue;

    internal void Sync(RadialMenuState state, RadialContext context, float deltaSeconds)
    {
        if (!state.IsVisible)
        {
            if (_canvas != null && _canvas.enabled) Hide();
            return;
        }

        EnsureBuilt();
        if (!_canvas.enabled)
        {
            _canvas.enabled = true;
            _group.alpha = 0f;
        }
        _group.alpha = Mathf.MoveTowards(_group.alpha, 1f, deltaSeconds * FadeSpeed);

        var labelChanged = false;
        var items = ControllerShortcutBindings.RadialItems;
        for (var i = 0; i < _sectors.Length; i++)
        {
            // Labels come from a few constant strings, so comparing them allocates nothing.
            var label = RadialMenuLabels.For(items[i], context);
            if (ReferenceEquals(label, _sectors[i].Label)) continue;
            _sectors[i].Label = label;
            labelChanged |= i == state.SelectedIndex;
        }

        if (state.SelectedIndex != _shownSelection || labelChanged) ShowSelection(state.SelectedIndex);
    }

    internal void Dispose()
    {
        if (_canvasGo != null) Object.Destroy(_canvasGo);
        _canvasGo = null;
        _canvas = null;
    }

    private void Hide()
    {
        _canvas.enabled = false;
        _shownSelection = int.MinValue;
    }

    private void ShowSelection(int selected)
    {
        _shownSelection = selected;
        for (var i = 0; i < _sectors.Length; i++)
        {
            var chosen = i == selected;
            var sector = _sectors[i];
            sector.Fill.color = chosen ? Chalk : Slate;
            sector.Outline.color = chosen ? Chalk : FaintChalk;
            if (sector.Icon != null) sector.Icon.color = chosen ? Ink : IdleIcon;
        }

        var aiming = selected >= 0;
        _pointer.gameObject.SetActive(aiming);
        _hubLabel.fontSize = aiming ? LabelFontSize : PromptFontSize;
        _hubLabel.text = aiming ? _sectors[selected].Label.ToUpperInvariant() : AimPrompt;
        _hint.text = aiming ? ReleasePrompt : "";
        if (!aiming) return;

        var angle = 360f / _sectors.Length * selected;
        var radians = angle * Mathf.Deg2Rad;
        _pointer.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * PointerDistance;
        // The game's arrow points left; this turns it to face the aimed sector.
        _pointer.localEulerAngles = new Vector3(0f, 0f, -90f - angle);
    }

    private void EnsureBuilt()
    {
        if (_canvasGo != null) return;
        GameUiAssetLibrary.EnsureHarvested();

        _canvasGo = new GameObject("CairnMP_RadialMenu");
        Object.DontDestroyOnLoad(_canvasGo);
        _canvas = _canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Under the multiplayer panel, which can be opened from this menu.
        _canvas.sortingOrder = 200;
        var scaler = _canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, SketchLayout.ReferenceHeight);
        scaler.matchWidthOrHeight = 1f;
        _group = _canvasGo.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        var backdrop = SketchUiKit.Make("Backdrop", _canvasGo.transform);
        SketchUiKit.Stretch(backdrop);
        SketchUiKit.FillColor(backdrop, Backdrop);

        BuildSectors();
        BuildHub();

        var hintGo = SketchUiKit.Make("Hint", _canvasGo.transform);
        SketchUiKit.Box(hintGo, new Vector2(0f, -HintOffset), new Vector2(600f, 40f));
        _hint = SketchUiKit.Label(hintGo.transform, "Text", "", 22f, Chalk, TextAlignmentOptions.Center);

        _canvas.enabled = false;
    }

    private void BuildSectors()
    {
        var items = ControllerShortcutBindings.RadialItems;
        var size = 2f * OuterRadius + 2f * StrokeWidth;
        var halfAngle = 180f / items.Length - SectorGapDegrees;
        var inner = InnerRadius / (size / 2f);
        var outer = OuterRadius / (size / 2f);
        var fill = SketchShapes.Sector(SectorTextureSize, inner, outer, halfAngle, 0f);
        var outline = SketchShapes.Sector(SectorTextureSize, inner, outer, halfAngle, StrokeWidth / (size / 2f));

        _sectors = new Sector[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            // Sectors run clockwise from straight up, as RadialMenuState aims them.
            var angle = 360f / items.Length * i;
            var sector = new Sector
            {
                Fill = Shape($"Sector{i}", fill, size, angle),
                Outline = Shape($"Outline{i}", outline, size, angle),
            };

            var icon = RadialMenuIcons.For(items[i]);
            if (icon != null)
            {
                var radians = angle * Mathf.Deg2Rad;
                var iconGo = SketchUiKit.Make($"Icon{i}", _canvasGo.transform);
                SketchUiKit.Box(iconGo, new Vector2(Mathf.Sin(radians), Mathf.Cos(radians))
                    * ((InnerRadius + OuterRadius) / 2f), new Vector2(IconSize, IconSize));
                sector.Icon = Draw(iconGo, icon);
            }
            _sectors[i] = sector;
        }
    }

    private void BuildHub()
    {
        var hubSize = 2f * HubRadius;
        var hub = SketchUiKit.Make("Hub", _canvasGo.transform);
        SketchUiKit.Box(hub, Vector2.zero, new Vector2(hubSize, hubSize));
        Draw(hub, SketchShapes.Disc(HubTextureSize)).color = HubFill;

        var rim = SketchUiKit.Make("HubRim", hub.transform);
        SketchUiKit.Stretch(rim);
        Draw(rim, SketchShapes.Ring(HubTextureSize, StrokeWidth * HubTextureSize / hubSize)).color = FaintChalk;

        var labelGo = SketchUiKit.Make("Label", hub.transform);
        SketchUiKit.Box(labelGo, Vector2.zero, new Vector2(hubSize - 30f, 90f));
        _hubLabel = SketchUiKit.Label(labelGo.transform, "Text", "", LabelFontSize, Chalk,
            TextAlignmentOptions.Center, logo: true);
        _hubLabel.enableWordWrapping = true;

        var pointer = SketchUiKit.Make("Pointer", _canvasGo.transform);
        _pointer = SketchUiKit.Box(pointer, Vector2.zero, new Vector2(18f, 22f));
        SketchUiKit.Simple(pointer, GameUiAssetLibrary.Arrow, Chalk);
    }

    private Image Shape(string name, Sprite sprite, float size, float angle)
    {
        var go = SketchUiKit.Make(name, _canvasGo.transform);
        SketchUiKit.Box(go, Vector2.zero, new Vector2(size, size));
        go.transform.localEulerAngles = new Vector3(0f, 0f, -angle);
        return Draw(go, sprite);
    }

    private static Image Draw(GameObject go, Sprite sprite)
    {
        var image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        return image;
    }
}
