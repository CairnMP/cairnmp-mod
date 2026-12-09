using System;
using System.Collections.Generic;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Networking;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// The multiplayer panel, in the game's own photo-mode skin.
///
/// One screen does one thing, on one of two panel shapes: a narrow one docked on the left for
/// the short screens, a wide one for the screens that compare things. Creating a climb puts
/// the mode beside the form, because the mode is what everyone will be playing and everything
/// else is a detail next to it; the rest of the screens exist to get you into a lobby and
/// back out of the panel.
/// </summary>
internal sealed class SketchMultiplayerPanel : IMultiplayerPanel
{
    private enum Screen { Home, Create, Join, Browse, Lobby }

    private const int MinSlots = 2, MaxSlots = 8, MaxBrowseRows = 5;
    private static readonly string[] VisLabels = { "Public", "Friends", "Private" };
    private static readonly LobbyVisibility[] VisValues =
        { LobbyVisibility.Public, LobbyVisibility.FriendsOnly, LobbyVisibility.Private };
    private static readonly IReadOnlyList<MultiplayerModeRules> ModeValues = MultiplayerModes.Available;
    private static readonly IReadOnlyList<ClimbWorld> WorldValues = ClimbWorlds.Available;
    private static readonly Color Refusal = new(0.82f, 0.38f, 0.33f, 1f);
    private const string RopeTeamPairNote = "Rope team is a pair: the lobby holds two climbers.";

    // Layout, in reference pixels from the top-left corner of a screen's body.
    private const float TitlePadding = 44f, TitleInfoWidth = 520f;
    private const float NarrowInset = 28f, NarrowRowWidth = 624f;
    private const float ColumnInset = 40f, ColumnWidth = 740f, ColumnGap = 40f;
    private const float SectionTop = 32f, RowsTop = 66f, ActionsTop = 550f;
    private const float BrowseRowWidth = 1520f;
    private const float BrowseNameX = 28f, BrowseModeX = 448f, BrowseDestinationX = 658f,
        BrowseHostX = 1068f, BrowseCountX = 1308f;
    private const float LobbyCodeWidth = 600f, LobbyRosterX = 700f, LobbyRosterWidth = 860f;

    private readonly SteamLobbyManager _lobby;
    private readonly Func<ClimbWorld, string> _whyUnavailable;

    private GameObject _canvasGo;
    private GameObject _contentGo;
    private GameObject _createModes, _createSettings;
    private RectTransform _panelRect;
    private Vector2 _contentSize;
    private bool _padInUse;
    private CanvasGroup _panelGroup, _bodyGroup;
    private Selectable _focusTarget;
    private float _searchDotsSeconds;
    private int _searchDots;
    private Screen _current = Screen.Home;
    private bool _visible, _isConnected, _isConnecting;
    private string _statusText = "Disconnected";
    private string _lobbyName = "";
    private IReadOnlyList<LobbyEntry> _lobbies;
    private string _codeDraft = "";
    private int _modeIndex, _worldIndex;
    private string _worldIssue;
    private int _browsePage;
    private bool _isBrowsing;
    private float _copyFeedbackSeconds, _memberRefreshSeconds;

    private readonly List<Button> _browseButtons = new();
    private readonly List<Button> _navigationButtons = new();
    private readonly List<Button> _settingButtons = new();
    private readonly List<Button> _slotButtons = new();
    private readonly List<GameObject> _memberRows = new();
    private readonly List<TextMeshProUGUI> _memberNames = new(), _memberRoles = new();
    private readonly List<Image> _modeToggles = new();

    private TextMeshProUGUI _statusLabel, _backKeyLabel, _backActionLabel;
    private TMP_InputField _codeInput;
    private string _autoLobbyName = "";
    private int _slots = MaxSlots, _visIndex;
    private TextMeshProUGUI _slotsLabel, _visLabel, _worldLabel, _worldNote, _createLabel, _joinLabel, _refreshLabel;
    private Button _createBtn, _joinBtn, _refreshBtn, _previousPage, _nextPage, _copyBtn;
    private Transform _browseList;
    private GameObject _browseEmpty;
    private TextMeshProUGUI _connCodeLabel, _connCountLabel, _connCopyLabel, _titleLabel, _titleInfo, _pageLabel;
    private GameObject _connStart, _connStartHint;
    private GameObject _quitSaveWarningGo;
    private Selectable _quitSaveWarningFocus;
    private Action _quitSaveWarningDismiss;
    private bool _quitSaveWarningWasVisible;

    public event Action<HostConfig> OnHostRequested;
    public event Action<string> OnJoinByCodeRequested;
    public event Action OnBrowseRequested;
    public event Action<ulong> OnJoinByLobbyIdRequested;
    public event Action OnDisconnectRequested;
    public event Action OnStartRequested;
    public event Action OnPanelClosed;

    public bool IsVisible => _visible;

    internal SketchMultiplayerPanel(SteamLobbyManager lobby, Func<ClimbWorld, string> whyUnavailable)
    {
        _lobby = lobby ?? throw new ArgumentNullException(nameof(lobby));
        _whyUnavailable = whyUnavailable ?? throw new ArgumentNullException(nameof(whyUnavailable));
        _slots = Mathf.Clamp(ModConfig.MaxPlayers?.Value ?? MaxSlots, MinSlots, MaxSlots);
    }

    private MultiplayerModeRules SelectedMode => ModeValues[Mathf.Clamp(_modeIndex, 0, ModeValues.Count - 1)];

    /// <summary>
    /// The size the lobby will have. <see cref="_slots"/> stays what the host asked for, so a
    /// look at Rope team does not cost them the size they had set for the other modes.
    /// </summary>
    private int LobbySize => MultiplayerModes.ClampLobbySize(SelectedMode.Mode, _slots, MaxSlots);
    private ClimbWorld SelectedWorld => WorldValues[Mathf.Clamp(_worldIndex, 0, WorldValues.Count - 1)];

    public void Show()
    {
        _visible = true;
        EnsureBuilt();
        if (_canvasGo != null) _canvasGo.SetActive(true);
    }

    public void Hide()
    {
        _visible = false;
        DestroyResources();
        OnPanelClosed?.Invoke();
    }

    public void Toggle() { if (_visible) Hide(); else Show(); }

    public void ShowQuitPitonSaveWarning(Action onContinue, Action onCancel)
    {
        if (onContinue == null) throw new ArgumentNullException(nameof(onContinue));
        if (onCancel == null) throw new ArgumentNullException(nameof(onCancel));
        // Overlay only — do not open the lobby panel over Cairn's pause menu.
        _quitSaveWarningWasVisible = _visible;
        EnsureBuilt();
        if (_canvasGo != null)
        {
            _canvasGo.SetActive(true);
            var canvas = _canvasGo.GetComponent<Canvas>();
            if (canvas != null) canvas.sortingOrder = 320;
        }
        ClearQuitSaveWarningUi();

        _quitSaveWarningGo = SketchUiKit.Make("QuitPitonSaveWarning", _canvasGo.transform);
        SketchUiKit.Stretch(_quitSaveWarningGo);
        SketchUiKit.FillColor(_quitSaveWarningGo, new Color(0f, 0f, 0f, 0.72f), raycast: true);
        SetCanvasChromeActiveExcept(_quitSaveWarningGo, false);

        // Frame sprite draws a mountain ridge across the top; keep labels below ContentT.
        var card = SketchUiKit.Make("Card", _quitSaveWarningGo.transform);
        SketchUiKit.Box(card, Vector2.zero, new Vector2(560f, 340f));
        SketchUiKit.Sliced(card, GameUiAssetLibrary.Frame, SketchUiKit.FrameTint);

        SketchUiKit.LabelBox(card.transform, "Title", new Vector2(0f, 36f), new Vector2(480f, 40f),
            "PITONS NOT SAVED", 26f, SketchUiKit.TextCream, TextAlignmentOptions.Center, logo: true);
        var body = SketchUiKit.LabelBox(card.transform, "Body", new Vector2(0f, -28f), new Vector2(480f, 110f),
            "Placed pitons will not be kept in this save. Have the follower collect them first so they are not lost.",
            18f, Refusal, TextAlignmentOptions.Center);
        body.enableWordWrapping = true;
        body.overflowMode = TextOverflowModes.Overflow;

        var continueGo = SketchUiKit.Make("Continue", card.transform);
        SketchUiKit.Box(continueGo, new Vector2(-120f, -120f), new Vector2(200f, 48f));
        var continueBtn = PrimaryButton(continueGo, "CONTINUE", out _, (UnityAction)(() =>
            {
                _quitSaveWarningDismiss = null;
                FinishQuitSaveWarningUi();
                onContinue();
            }));
        var cancelGo = SketchUiKit.Make("Cancel", card.transform);
        SketchUiKit.Box(cancelGo, new Vector2(120f, -120f), new Vector2(200f, 48f));
        SketchUiKit.Sliced(cancelGo, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);
        SketchUiKit.Label(cancelGo.transform, "Label", "CANCEL", 18f, SketchUiKit.TextDim,
            TextAlignmentOptions.Center);
        var cancelBtn = SketchUiKit.MakeButton(cancelGo, (UnityAction)(() =>
        {
            _quitSaveWarningDismiss = null;
            FinishQuitSaveWarningUi();
            // RopeTeamQuitSaveWarningPatch.CancelWarning restores Cairn pause focus.
            onCancel();
        }));

        WireQuitWarningNavigation(continueBtn, cancelBtn);
        _quitSaveWarningFocus = continueBtn;
        _quitSaveWarningDismiss = () =>
        {
            // Pause is closing — do not fight Cairn for selection.
            FinishQuitSaveWarningUi();
            onCancel();
        };
        FocusQuitSaveWarning();
    }

    public void DismissQuitPitonSaveWarning()
    {
        var dismiss = _quitSaveWarningDismiss;
        _quitSaveWarningDismiss = null;
        if (dismiss != null) dismiss();
        else FinishQuitSaveWarningUi();
    }

    private static void WireQuitWarningNavigation(Button continueBtn, Button cancelBtn)
    {
        if (continueBtn == null || cancelBtn == null) return;
        var contNav = continueBtn.navigation;
        contNav.mode = Navigation.Mode.Explicit;
        contNav.selectOnLeft = cancelBtn;
        contNav.selectOnRight = cancelBtn;
        contNav.selectOnUp = null;
        contNav.selectOnDown = null;
        continueBtn.navigation = contNav;

        var cancelNav = cancelBtn.navigation;
        cancelNav.mode = Navigation.Mode.Explicit;
        cancelNav.selectOnLeft = continueBtn;
        cancelNav.selectOnRight = continueBtn;
        cancelNav.selectOnUp = null;
        cancelNav.selectOnDown = null;
        cancelBtn.navigation = cancelNav;
    }

    private void FocusQuitSaveWarning()
    {
        if (_quitSaveWarningFocus == null) return;
        var eventSystem = EventSystem.current;
        if (eventSystem == null) return;
        eventSystem.SetSelectedGameObject(_quitSaveWarningFocus.gameObject);
    }

    private void TickQuitSaveWarningFocus(float dt)
    {
        if (_quitSaveWarningGo == null || _quitSaveWarningFocus == null) return;
        SketchMotion.Tick(dt);
        var eventSystem = EventSystem.current;
        if (eventSystem == null) return;
        var selected = eventSystem.currentSelectedGameObject;
        if (selected != null && selected.transform.IsChildOf(_quitSaveWarningGo.transform))
            return;
        eventSystem.SetSelectedGameObject(_quitSaveWarningFocus.gameObject);
    }

    private void FinishQuitSaveWarningUi()
    {
        ClearQuitSaveWarningUi();
        SetCanvasChromeActiveExcept(null, true);
        if (_canvasGo != null)
        {
            var canvas = _canvasGo.GetComponent<Canvas>();
            if (canvas != null) canvas.sortingOrder = 210;
            if (!_quitSaveWarningWasVisible)
                _canvasGo.SetActive(false);
        }
    }

    private void ClearQuitSaveWarningUi()
    {
        _quitSaveWarningFocus = null;
        if (_quitSaveWarningGo == null) return;
        // Hide immediately so the full-screen raycast blocker is gone before Destroy.
        _quitSaveWarningGo.SetActive(false);
        Object.Destroy(_quitSaveWarningGo);
        _quitSaveWarningGo = null;
    }

    private void SetCanvasChromeActiveExcept(GameObject except, bool active)
    {
        if (_canvasGo == null) return;
        var root = _canvasGo.transform;
        for (var i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i).gameObject;
            if (except != null && child == except) continue;
            child.SetActive(active);
        }
    }

    private void EnsureBuilt()
    {
        if (_canvasGo != null) return;
        GameUiAssetLibrary.EnsureHarvested(force: true);

        _canvasGo = new GameObject("CairnMP_SketchPanel");
        Object.DontDestroyOnLoad(_canvasGo);

        var canvas = _canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 210;

        var scaler = _canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, SketchLayout.ReferenceHeight);
        // Keep the complete frame visible on ultrawide displays as well as 16:9.
        scaler.matchWidthOrHeight = 1f;
        _canvasGo.AddComponent<GraphicRaycaster>();

        var dim = SketchUiKit.Make("Dim", _canvasGo.transform);
        SketchUiKit.Stretch(dim);
        SketchUiKit.FillColor(dim, new Color(0f, 0f, 0f, 0.55f), raycast: true);

        // Matching height leaves a 4:3 or 16:10 canvas narrower than the wide panel, so the
        // whole stage shrinks until that panel and its margins fit.
        var stage = SketchUiKit.Make("Stage", _canvasGo.transform);
        SketchUiKit.Stretch(stage);
        var canvasWidth = SketchLayout.ReferenceHeight * UnityEngine.Screen.width
            / Mathf.Max(1, UnityEngine.Screen.height);
        var fit = Mathf.Min(1f, canvasWidth / (SketchLayout.WideWidth + 2f * SketchLayout.MinSideMargin));
        stage.transform.localScale = new Vector3(fit, fit, 1f);

        var panel = SketchUiKit.Make("Panel", stage.transform);
        _panelRect = SketchUiKit.Place(panel, 0f, 0f, 0f, 0f);
        _panelGroup = panel.AddComponent<CanvasGroup>();

        var frame = SketchUiKit.Make("Frame", panel.transform);
        SketchUiKit.Rect(frame, Vector2.zero, Vector2.one,
            new Vector2(-SketchLayout.FrameL, -SketchLayout.FrameB),
            new Vector2(SketchLayout.FrameR, SketchLayout.FrameT));
        SketchUiKit.Sliced(frame, GameUiAssetLibrary.Frame, SketchUiKit.FrameTint);

        _contentGo = SketchUiKit.Make("Content", panel.transform);
        SketchUiKit.Rect(_contentGo, Vector2.zero, Vector2.one,
            new Vector2(SketchLayout.ContentL, SketchLayout.ContentB),
            new Vector2(-SketchLayout.ContentR, -SketchLayout.ContentT));

        BuildFooter();
        SwitchTo(_isConnected ? Screen.Lobby : _current == Screen.Lobby ? Screen.Home : _current);

        // The window arrives rather than appearing: a short rise from slightly small reads as
        // the panel opening, and covers the frame where the first screen is still building.
        SketchMotion.FadeIn(_panelGroup, _panelRect, 0.965f);
    }

    /// <summary>
    /// The line under every screen: what the connection is doing on the left, the way out on
    /// the right. The way out is a button as well as a hint, because the frame has no close
    /// box for the mouse.
    /// </summary>
    private void BuildFooter()
    {
        var footer = SketchUiKit.Make("Footer", _canvasGo.transform);
        SketchUiKit.Rect(footer, Vector2.zero, new Vector2(1f, 0f),
            new Vector2(SketchLayout.FooterInset, 36f), new Vector2(-SketchLayout.FooterInset, 100f));

        var status = SketchUiKit.Make("Status", footer.transform);
        SketchUiKit.Rect(status, Vector2.zero, new Vector2(0.6f, 1f));
        _statusLabel = SketchUiKit.Label(status.transform, "Text", _statusText, 20f, SketchUiKit.TextDim,
            TextAlignmentOptions.Left);
        _statusLabel.enableWordWrapping = true;

        var back = SketchUiKit.Make("Back", footer.transform);
        SketchUiKit.Rect(back, new Vector2(1f, 0f), Vector2.one, new Vector2(-250f, 4f), new Vector2(0f, -4f));
        SketchUiKit.Sliced(back, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);

        var key = SketchUiKit.Make("Key", back.transform);
        SketchUiKit.Box(key, new Vector2(-66f, 0f), new Vector2(94f, 38f));
        SketchUiKit.Sliced(key, GameUiAssetLibrary.RowBg, Color.white);
        _backKeyLabel = SketchUiKit.Label(key.transform, "Text", "", 18f, SketchUiKit.ButtonText,
            TextAlignmentOptions.Center);
        _backActionLabel = SketchUiKit.LabelBox(back.transform, "Action", new Vector2(56f, 0f),
            new Vector2(110f, 38f), "", 20f, SketchUiKit.TextCream, TextAlignmentOptions.Left);
        SketchUiKit.MakeButton(back, (UnityAction)StepBack);
    }

    /// <summary>
    /// Names the way out for the device in use. A controller's east button closes the panel
    /// from any screen; Escape steps back first.
    /// </summary>
    private void RefreshLegend()
    {
        if (_backKeyLabel == null) return;
        var pad = _padInUse ? Gamepad.current : null;
        _backKeyLabel.text = pad != null ? pad.buttonEast.displayName : "Esc";
        _backActionLabel.text = pad != null || _current is Screen.Home or Screen.Lobby ? "Close" : "Back";
    }

    private void TrackInputDevice()
    {
        var pad = Gamepad.current;
        var padUsed = pad != null && (pad.buttonSouth.isPressed
            || pad.dpad.ReadValue().sqrMagnitude > 0.25f
            || pad.leftStick.ReadValue().sqrMagnitude > 0.25f);
        var mouse = Mouse.current;
        var deskUsed = Keyboard.current?.anyKey.wasPressedThisFrame == true
            || (mouse != null && mouse.delta.ReadValue().sqrMagnitude > 0.01f);
        if (padUsed == deskUsed || padUsed == _padInUse) return;

        _padInUse = padUsed;
        RefreshLegend();
    }

    /// <summary>
    /// Sizes and docks the panel for a screen. The panel is the rectangle the frame hugs; the
    /// content area sits inside it by SketchLayout's frozen insets, so both follow from the
    /// content size the screen asks for.
    /// </summary>
    private void ShapePanel(Screen screen)
    {
        var narrow = screen is Screen.Home or Screen.Join;
        _contentSize = narrow
            ? new Vector2(SketchLayout.NarrowWidth, SketchLayout.NarrowHeight)
            : new Vector2(SketchLayout.WideWidth, SketchLayout.WideHeight);

        _panelRect.anchorMin = _panelRect.anchorMax = _panelRect.pivot = new Vector2(narrow ? 0f : 0.5f, 1f);
        _panelRect.sizeDelta = new Vector2(
            _contentSize.x + SketchLayout.ContentL + SketchLayout.ContentR,
            _contentSize.y + SketchLayout.ContentB + SketchLayout.ContentT);
        _panelRect.anchoredPosition = narrow
            ? new Vector2(SketchLayout.NarrowLeft - SketchLayout.ContentL,
                SketchLayout.ContentT - SketchLayout.NarrowTop)
            : new Vector2((SketchLayout.ContentR - SketchLayout.ContentL) / 2f,
                SketchLayout.ContentT - SketchLayout.WideTop);
    }

    private void SwitchTo(Screen screen)
    {
        if (_isConnecting && _contentGo != null && _contentGo.transform.childCount > 0) return;
        if (_codeInput != null) _codeDraft = _codeInput.text ?? "";
        _current = screen;
        if (_contentGo == null) return;
        ClearScreenRefs();
        DestroyChildren(_contentGo.transform);
        ShapePanel(screen);

        BuildTitle(screen);
        var body = SketchUiKit.MakeAt(_contentGo.transform, "BodyPanel", 0f, SketchLayout.BodyTop,
            _contentSize.x, _contentSize.y - SketchLayout.BodyTop);
        SketchUiKit.Sliced(body, GameUiAssetLibrary.PanelBody, SketchUiKit.PanelTint);
        _bodyGroup = body.AddComponent<CanvasGroup>();

        switch (screen)
        {
            case Screen.Home: BuildHome(body.transform); break;
            case Screen.Create: BuildCreate(body.transform); break;
            case Screen.Join: BuildJoin(body.transform); break;
            case Screen.Browse: BuildBrowse(body.transform); break;
            case Screen.Lobby: BuildLobby(body.transform); break;
        }

        UpdateStatusLabel();
        UpdateInteractable();
        RefreshLegend();
        SketchMotion.FadeIn(_bodyGroup);
        FocusScreen();
        if (screen == Screen.Browse) RequestBrowse();
    }

    /// <summary>
    /// Rebuilds the navigation order and hands the controller its starting point. Called on
    /// every screen change, and again whenever the lobby list is redrawn under it.
    /// </summary>
    private void FocusScreen()
    {
        ChainNavigation();
        var eventSystem = EventSystem.current;
        if (eventSystem == null || _focusTarget == null) return;
        eventSystem.SetSelectedGameObject(_focusTarget.gameObject);
    }

    private void BuildTitle(Screen screen)
    {
        var title = SketchUiKit.MakeAt(_contentGo.transform, "TitlePanel", 0f, 0f,
            _contentSize.x, SketchLayout.TitleHeight);
        SketchUiKit.Sliced(title, GameUiAssetLibrary.PanelTitle, SketchUiKit.PanelTint);

        var subtitle = SubtitleOf(screen);
        var info = InfoOf(screen);
        var infoWidth = info == null ? 0f : TitleInfoWidth;
        var width = _contentSize.x - 2f * TitlePadding;
        _titleLabel = SketchUiKit.LabelAt(title.transform, "Title", TitlePadding, subtitle == null ? 36f : 20f,
            width - infoWidth, 52f, HeadlineOf(screen), 44f, SketchUiKit.TextCream,
            TextAlignmentOptions.Left, logo: true);
        if (subtitle != null)
            SketchUiKit.LabelAt(title.transform, "Subtitle", TitlePadding, 76f, width, 28f,
                subtitle, 19f, SketchUiKit.TextDim, TextAlignmentOptions.Left);
        if (info != null)
            _titleInfo = SketchUiKit.LabelAt(title.transform, "Info", TitlePadding + width - infoWidth, 46f,
                infoWidth, 32f, info, 20f, SketchUiKit.TextDim, TextAlignmentOptions.Right);
    }

    private string HeadlineOf(Screen screen) => screen switch
    {
        Screen.Create => "NEW CLIMB",
        Screen.Join => "JOIN A CLIMB",
        Screen.Browse => "PUBLIC CLIMBS",
        Screen.Lobby => LobbyTitle(),
        _ => "MULTIPLAYER",
    };

    private static string SubtitleOf(Screen screen) => screen switch
    {
        Screen.Home => "Climb together",
        Screen.Create => "Everyone plays by the rules you pick here",
        Screen.Join => "Ask your friend for their lobby code",
        Screen.Browse => "Open lobbies looking for climbers",
        _ => null,
    };

    /// <summary>The short text on the right of the title strip, or null when a screen has
    /// none. The lobby browser fills its own once the search comes back.</summary>
    private string InfoOf(Screen screen) => screen switch
    {
        Screen.Browse => "",
        Screen.Lobby => $"{_lobby.CurrentModeRules.Name} - " +
            MultiplayerModeText.Badge(_lobby.CurrentModeRules, _lobby.CurrentWorld),
        _ => null,
    };

    /// <summary>Rebuilds the navigation order over what can take focus right now.</summary>
    private void ChainNavigation()
    {
        // Same reasoning as the motion tick: losing the navigation order is a nuisance,
        // losing the panel is not.
        try
        {
            _focusTarget = _createModes != null
                ? SketchFocus.ApplyColumns(_createModes, _createSettings)
                : SketchFocus.Apply(_contentGo);
        }
        catch (Exception exception)
        {
            _focusTarget = null;
            ModLog.Warning($"[Panel] Explicit navigation unavailable: {exception.Message}");
        }
    }

    private string LobbyTitle()
    {
        var name = string.IsNullOrEmpty(_lobby.CurrentLobbyName) ? _lobbyName : _lobby.CurrentLobbyName;
        return string.IsNullOrEmpty(name) ? "LOBBY" : name;
    }

    private void BuildHome(Transform body)
    {
        BuildHomeRow(body, 30f, GameUiAssetLibrary.IconMountain, "CREATE A CLIMB",
            "Pick a game mode and open a lobby", () => SwitchTo(Screen.Create));
        BuildHomeRow(body, 154f, GameUiAssetLibrary.IconSilhouette, "JOIN WITH A CODE",
            "Enter the code a friend gave you", () => SwitchTo(Screen.Join));
        BuildHomeRow(body, 278f, GameUiAssetLibrary.IconLens, "BROWSE CLIMBS",
            "Find a public lobby to join", () => SwitchTo(Screen.Browse));
    }

    private void BuildHomeRow(Transform body, float y, string icon, string title, string subtitle, Action onClick)
    {
        var row = SketchUiKit.MakeAt(body, "Row_" + title, NarrowInset, y, NarrowRowWidth, 112f);
        SketchUiKit.Sliced(row, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);

        var iconImage = SketchUiKit.Simple(SketchUiKit.MakeAt(row.transform, "Icon", 28f, 32f, 48f, 48f),
            icon, SketchUiKit.IconActive);
        // A pictogram that is not there says nothing as a white square: leave the gap.
        iconImage.enabled = GameUiAssetLibrary.Has(icon);
        var titleLabel = SketchUiKit.LabelAt(row.transform, "Title", 100f, 22f, 496f, 40f, title, 30f,
            SketchUiKit.TextCream, TextAlignmentOptions.Left, logo: true);
        var subtitleLabel = SketchUiKit.LabelAt(row.transform, "Subtitle", 100f, 64f, 496f, 30f, subtitle, 19f,
            SketchUiKit.TextDim, TextAlignmentOptions.Left);

        _navigationButtons.Add(CursorButton(row, onClick, iconImage, titleLabel, subtitleLabel));
    }

    /// <summary>
    /// The mode and the lobby's settings, side by side: the mode is what everyone will be
    /// playing, so it stays in view while the rest of the form is filled in.
    /// </summary>
    private void BuildCreate(Transform body)
    {
        var height = _contentSize.y - SketchLayout.BodyTop;
        _createModes = SketchUiKit.MakeAt(body, "Modes", ColumnInset, 0f, ColumnWidth, height);
        _createSettings = SketchUiKit.MakeAt(body, "Settings", ColumnInset + ColumnWidth + ColumnGap, 0f,
            ColumnWidth, height);

        var modes = _createModes.transform;
        SectionLabel(modes, 0f, ColumnWidth, "GAME MODE", TextAlignmentOptions.Left);
        for (var index = 0; index < ModeValues.Count; index++)
            BuildModeCard(modes, RowsTop + index * 158f, index);
        BackButton(modes, 0f, ActionsTop, 220f);

        var settings = _createSettings.transform;
        SectionLabel(settings, 0f, ColumnWidth, "CLIMB SETTINGS", TextAlignmentOptions.Left);

        // Where comes first: it is the one choice a guest may not be able to follow.
        var worldCell = SketchUiKit.RowStrip(settings, "Destination", RowsTop, ColumnWidth);
        _worldLabel = SketchUiKit.Stepper(worldCell, ClimbWorlds.Name(SelectedWorld),
            (UnityAction)(() => CycleWorld(-1)), (UnityAction)(() => CycleWorld(+1)));

        _autoLobbyName = $"{GetLocalPlayerName()}'s climb";
        var nameCell = SketchUiKit.RowStrip(settings, "Lobby name", RowsTop + 80f, ColumnWidth, 420f);
        SketchUiKit.Label(nameCell, "Value", _autoLobbyName, 20f, SketchUiKit.TextCream, TextAlignmentOptions.Right);

        var slotsCell = SketchUiKit.RowStrip(settings, "Slots", RowsTop + 160f, ColumnWidth);
        _slotsLabel = SketchUiKit.Stepper(slotsCell, LobbySize.ToString(),
            (UnityAction)(() => AdjustSlots(-1)), (UnityAction)(() => AdjustSlots(+1)));

        var visCell = SketchUiKit.RowStrip(settings, "Visibility", RowsTop + 240f, ColumnWidth);
        _visLabel = SketchUiKit.Stepper(visCell, VisLabels[_visIndex],
            (UnityAction)(() => CycleVisibility(-1)), (UnityAction)(() => CycleVisibility(+1)));

        foreach (var button in worldCell.GetComponentsInChildren<Button>()) _settingButtons.Add(button);
        foreach (var button in slotsCell.GetComponentsInChildren<Button>()) _slotButtons.Add(button);
        foreach (var button in visCell.GetComponentsInChildren<Button>()) _settingButtons.Add(button);

        _worldNote = SketchUiKit.LabelAt(settings, "Note", 22f, RowsTop + 324f, ColumnWidth - 44f, 60f, "",
            18f, SketchUiKit.TextDim, TextAlignmentOptions.TopLeft);
        _worldNote.enableWordWrapping = true;

        _createBtn = PrimaryButton(SketchUiKit.MakeAt(settings, "Create", 0f, ActionsTop, ColumnWidth, 72f),
            "CREATE LOBBY", out _createLabel, (UnityAction)OnCreateClicked);

        RefreshModes();
    }

    private void BuildModeCard(Transform parent, float y, int index)
    {
        var rules = ModeValues[index];
        var card = SketchUiKit.MakeAt(parent, "Mode_" + rules.Mode, 0f, y, ColumnWidth, 148f);
        SketchUiKit.Sliced(card, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);

        var chosen = SketchUiKit.Simple(SketchUiKit.MakeAt(card.transform, "Chosen", ColumnWidth - 66f, 16f, 40f, 36f),
            GameUiAssetLibrary.ToggleOff, SketchUiKit.IconActive);
        _modeToggles.Add(chosen);

        var name = SketchUiKit.LabelAt(card.transform, "Name", 26f, 16f, 420f, 36f, rules.Name.ToUpperInvariant(),
            28f, SketchUiKit.TextCream, TextAlignmentOptions.Left, logo: true);
        var difficulty = SketchUiKit.LabelAt(card.transform, "Difficulty", ColumnWidth - 302f, 20f, 220f, 28f,
            MultiplayerModeText.DifficultyName(rules.Difficulty), 17f, SketchUiKit.TextDim, TextAlignmentOptions.Right);
        var summary = SketchUiKit.LabelAt(card.transform, "Summary", 26f, 58f, ColumnWidth - 52f, 52f, rules.Summary,
            19f, SketchUiKit.TextDim, TextAlignmentOptions.TopLeft);
        summary.enableWordWrapping = true;
        var promise = SketchUiKit.LabelAt(card.transform, "Rules", 26f, 114f, ColumnWidth - 52f, 24f,
            MultiplayerModeText.PromiseLine(rules), 17f, SketchUiKit.TextDim, TextAlignmentOptions.Left);

        var captured = index;
        _navigationButtons.Add(CursorButton(card, () =>
        {
            _modeIndex = captured;
            RefreshModes();
            // The slot arrows come and go with the mode, and the order must not lead to a dead one.
            ChainNavigation();
        }, chosen, name, difficulty, summary, promise));
    }

    /// <summary>
    /// Marks the chosen mode and applies what it changes on the rest of the form: a rope team
    /// is a pair, and the note under the settings speaks for the mode as well.
    /// </summary>
    private void RefreshModes()
    {
        for (var index = 0; index < _modeToggles.Count; index++)
            _modeToggles[index].sprite = GameUiAssetLibrary.Get(
                index == _modeIndex ? GameUiAssetLibrary.ToggleOn : GameUiAssetLibrary.ToggleOff);

        if (_slotsLabel != null) _slotsLabel.text = LobbySize.ToString();
        RefreshDestination();
    }

    private void CycleWorld(int d)
    {
        if (_isConnecting || _isConnected) return;
        _worldIndex = ((_worldIndex + d) % WorldValues.Count + WorldValues.Count) % WorldValues.Count;
        RefreshDestination();
    }

    /// <summary>
    /// Asks the game whether this player could launch the chosen destination, and says so
    /// before the lobby exists: a host who cannot go would only find out once everyone else
    /// had left the menu. A Summit world that can be launched still gets a word on what
    /// changes there.
    /// </summary>
    private void RefreshDestination()
    {
        var world = SelectedWorld;
        _worldIssue = _whyUnavailable(world);
        if (_worldLabel != null) _worldLabel.text = ClimbWorlds.Name(world);
        if (_worldNote != null)
        {
            _worldNote.text = _worldIssue ?? FormNote(world);
            _worldNote.color = _worldIssue != null ? Refusal : SketchUiKit.TextDim;
        }
        UpdateInteractable();
    }

    private string FormNote(ClimbWorld world)
    {
        if (!ClimbWorlds.IsStory(world)) return ClimbWorlds.SummitNote(world);
        return SelectedMode.Mode == MultiplayerMode.RopeTeam ? RopeTeamPairNote : "";
    }

    private void BuildJoin(Transform body)
    {
        SectionLabel(body, NarrowInset, NarrowRowWidth, "LOBBY CODE", TextAlignmentOptions.Left);
        var field = SketchUiKit.MakeAt(body, "Code", NarrowInset, 66f, NarrowRowWidth, 96f);
        _codeInput = SketchUiKit.NativeField(field.transform, "XXXX-XXXX", 16);
        _codeInput.text = _codeDraft;
        _codeInput.textComponent.fontSize = 40f;
        _codeInput.textComponent.alignment = TextAlignmentOptions.Center;
        _codeInput.onValueChanged.AddListener((UnityAction<string>)(_ => UpdateInteractable()));

        var hint = SketchUiKit.LabelAt(body, "Hint", NarrowInset, 178f, NarrowRowWidth, 90f,
            "The host sees the code on their lobby screen. The game mode is theirs to choose, and you will play by it.",
            19f, SketchUiKit.TextDim, TextAlignmentOptions.TopLeft);
        hint.enableWordWrapping = true;

        BackButton(body, NarrowInset, 318f, 200f);
        _joinBtn = PrimaryButton(SketchUiKit.MakeAt(body, "Join", NarrowInset + 216f, 318f, NarrowRowWidth - 216f, 72f),
            "JOIN", out _joinLabel, (UnityAction)OnJoinClicked);
    }

    private void BuildBrowse(Transform body)
    {
        SectionLabel(body, ColumnInset + BrowseNameX, 400f, "LOBBY", TextAlignmentOptions.Left);
        SectionLabel(body, ColumnInset + BrowseModeX, 200f, "GAME MODE", TextAlignmentOptions.Left);
        SectionLabel(body, ColumnInset + BrowseDestinationX, 400f, "DESTINATION", TextAlignmentOptions.Left);
        SectionLabel(body, ColumnInset + BrowseHostX, 230f, "HOST", TextAlignmentOptions.Left);
        SectionLabel(body, ColumnInset + BrowseCountX, 184f, "CLIMBERS", TextAlignmentOptions.Right);

        _browseList = body;
        _browseEmpty = SketchUiKit.MakeAt(body, "Empty", ColumnInset, 200f, BrowseRowWidth, 90f);
        var emptyLabel = SketchUiKit.Label(_browseEmpty.transform, "T",
            "No public lobbies right now.\nRefresh, or open one of your own.",
            20f, SketchUiKit.TextDim, TextAlignmentOptions.Center);
        emptyLabel.enableWordWrapping = true;

        BackButton(body, ColumnInset, ActionsTop, 220f);

        var pager = SketchUiKit.MakeAt(body, "Pager", ColumnInset + (BrowseRowWidth - 240f) / 2f, ActionsTop, 240f, 72f);
        _previousPage = SketchUiKit.ArrowButton(pager.transform, new Vector2(-90f, 0f), new Vector2(32f, 38f), true,
            (UnityAction)(() => ChangeBrowsePage(-1))).GetComponent<Button>();
        _nextPage = SketchUiKit.ArrowButton(pager.transform, new Vector2(90f, 0f), new Vector2(32f, 38f), false,
            (UnityAction)(() => ChangeBrowsePage(1))).GetComponent<Button>();
        _pageLabel = SketchUiKit.LabelBox(pager.transform, "Page", Vector2.zero, new Vector2(130f, 30f),
            "", 20f, SketchUiKit.TextDim, TextAlignmentOptions.Center);

        _refreshBtn = SecondaryButton(
            SketchUiKit.MakeAt(body, "Refresh", ColumnInset + BrowseRowWidth - 220f, ActionsTop, 220f, 72f),
            _isBrowsing ? "SEARCHING..." : "REFRESH", out _refreshLabel, (UnityAction)RequestBrowse);

        RenderBrowseRows();
    }

    private void RenderBrowseRows()
    {
        if (_browseList == null) return;
        _browseButtons.Clear();
        var toKill = new List<GameObject>();
        for (int i = 0; i < _browseList.childCount; i++)
        {
            var ch = _browseList.GetChild(i);
            if (ch != null && ch.name.StartsWith("LobbyRow")) toKill.Add(ch.gameObject);
        }
        foreach (var go in toKill) { go.SetActive(false); Object.Destroy(go); }

        int count = _lobbies?.Count ?? 0;
        if (_browseEmpty != null) _browseEmpty.SetActive(count == 0 && !_isBrowsing);
        int pageCount = Math.Max(1, (count + MaxBrowseRows - 1) / MaxBrowseRows);
        _browsePage = Mathf.Clamp(_browsePage, 0, pageCount - 1);
        if (_pageLabel != null) _pageLabel.text = $"{_browsePage + 1} / {pageCount}";
        if (_titleInfo != null)
            _titleInfo.text = _isBrowsing ? "Searching for lobbies..." : $"{count} public lobbies";

        int first = _browsePage * MaxBrowseRows;
        int shown = Mathf.Min(count - first, MaxBrowseRows);
        for (int i = 0; i < shown; i++)
            BuildBrowseRow(_lobbies[first + i], RowsTop + i * 88f);

        UpdateInteractable();
        if (_current == Screen.Browse) FocusScreen();
    }

    private void BuildBrowseRow(LobbyEntry entry, float y)
    {
        var row = SketchUiKit.MakeAt(_browseList, "LobbyRow", ColumnInset, y, BrowseRowWidth, 84f);
        SketchUiKit.Sliced(row, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);

        bool full = entry.MaxPlayers > 0 && entry.PlayerCount >= entry.MaxPlayers;
        var ink = full ? SketchUiKit.TextDim : SketchUiKit.TextCream;
        var name = BrowseCell(row, "Name", BrowseNameX, 400f, entry.Name, 24f, ink, TextAlignmentOptions.Left);
        var mode = BrowseCell(row, "Mode", BrowseModeX, 200f, MultiplayerModes.RulesFor(entry.Mode).Name, 20f, ink,
            TextAlignmentOptions.Left);
        // The mode and the destination are what the lobby is, so they sit beside its name
        // rather than behind a click. A destination this player's game cannot open is flagged
        // here, before they join a climb they could not follow.
        var blocked = _whyUnavailable(entry.World) != null;
        var destination = BrowseCell(row, "Destination", BrowseDestinationX, 400f,
            ClimbWorlds.Name(entry.World) + (blocked ? " - not available to you" : ""), 20f,
            blocked ? Refusal : ink, TextAlignmentOptions.Left);
        var host = BrowseCell(row, "Host", BrowseHostX, 230f, entry.HostName, 20f, ink, TextAlignmentOptions.Left);
        var players = BrowseCell(row, "Count", BrowseCountX, 184f,
            full ? "FULL" : $"{entry.PlayerCount} / {entry.MaxPlayers}", 20f, ink, TextAlignmentOptions.Right);

        ulong id = entry.LobbyId;
        var button = CursorButton(row, () =>
        {
            if (!_isConnecting && !_isConnected && !_isBrowsing && !full) OnJoinByLobbyIdRequested?.Invoke(id);
        }, name, mode, destination, host, players);
        button.interactable = !full && !_isConnecting && !_isConnected && !_isBrowsing;
        // Full lobbies stay disabled when connection state changes.
        if (!full) _browseButtons.Add(button);
    }

    private static TextMeshProUGUI BrowseCell(GameObject row, string name, float x, float width, string text,
        float fontSize, Color color, TextAlignmentOptions align)
        => SketchUiKit.LabelAt(row.transform, name, x, 0f, width, 84f, text, fontSize, color, align);

    private void RequestBrowse()
    {
        if (_isBrowsing || _isConnecting || _isConnected) return;
        _isBrowsing = true;
        if (_refreshLabel != null) _refreshLabel.text = "SEARCHING...";
        RenderBrowseRows();
        OnBrowseRequested?.Invoke();
    }

    private void ChangeBrowsePage(int direction)
    {
        if (_isConnecting || _isBrowsing) return;
        _browsePage += direction;
        RenderBrowseRows();
    }

    private void BuildLobby(Transform body)
    {
        SectionLabel(body, ColumnInset, LobbyCodeWidth, "LOBBY CODE", TextAlignmentOptions.Left);
        _connCodeLabel = SketchUiKit.LabelAt(body, "Code", ColumnInset, 60f, 440f, 88f, "----", 64f,
            SketchUiKit.TextCream, TextAlignmentOptions.Left, logo: true);
        _copyBtn = SecondaryButton(SketchUiKit.MakeAt(body, "Copy", ColumnInset + 460f, 77f, 140f, 54f),
            "COPY", out _connCopyLabel, (UnityAction)OnCopyClicked);
        SketchUiKit.LabelAt(body, "CodeHint", ColumnInset, 156f, LobbyCodeWidth, 28f,
            "Share this code so friends can join.", 18f, SketchUiKit.TextDim, TextAlignmentOptions.Left);

        // The mode, restated where it still matters: nobody should have to remember what was
        // picked two screens ago.
        var rules = _lobby.CurrentModeRules;
        BuildLobbyFact(body, 206f, "Game mode", rules.Name);
        BuildLobbyFact(body, 262f, "Destination", ClimbWorlds.Name(_lobby.CurrentWorld));
        BuildLobbyFact(body, 318f, "If you fall", MultiplayerModeText.PromiseLine(rules));

        SectionLabel(body, LobbyRosterX, 400f, "CLIMBERS", TextAlignmentOptions.Left);
        _connCountLabel = SectionLabel(body, LobbyRosterX + LobbyRosterWidth - 200f, 200f, "", TextAlignmentOptions.Right);
        for (int i = 0; i < MaxSlots; i++)
        {
            var row = SketchUiKit.MakeAt(body, "PlayerRow", LobbyRosterX, RowsTop + i * 56f, LobbyRosterWidth, 50f);
            SketchUiKit.Sliced(row, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint);
            _memberRows.Add(row);
            _memberNames.Add(SketchUiKit.LabelAt(row.transform, "Name", 22f, 0f, 560f, 50f, "", 22f,
                SketchUiKit.TextCream, TextAlignmentOptions.Left));
            _memberRoles.Add(SketchUiKit.LabelAt(row.transform, "Role", LobbyRosterWidth - 262f, 0f, 240f, 50f, "",
                16f, SketchUiKit.TextCream, TextAlignmentOptions.Right));
        }

        _connStart = PrimaryButton(SketchUiKit.MakeAt(body, "Start", LobbyRosterX, ActionsTop, 560f, 72f),
            "START CLIMB", out _, (UnityAction)(() => OnStartRequested?.Invoke())).gameObject;
        // A guest whose game cannot open the destination reads why here, while there is still
        // time to sort it out or leave, instead of being the one left behind at the start.
        var worldIssue = _whyUnavailable(_lobby.CurrentWorld);
        var startHint = SketchUiKit.LabelAt(body, "StartHint", LobbyRosterX, ActionsTop, 560f, 72f,
            worldIssue ?? "Waiting for the host to start", 18f,
            worldIssue != null ? Refusal : SketchUiKit.TextDim, TextAlignmentOptions.Left);
        startHint.enableWordWrapping = true;
        _connStartHint = startHint.gameObject;

        SecondaryButton(SketchUiKit.MakeAt(body, "LeaveLobby", LobbyRosterX + 580f, ActionsTop, 280f, 72f),
            "LEAVE LOBBY", out _, (UnityAction)(() => OnDisconnectRequested?.Invoke()));

        RefreshLobby();
    }

    private static void BuildLobbyFact(Transform body, float y, string label, string value)
    {
        SketchUiKit.LabelAt(body, "Fact_" + label, ColumnInset, y, 190f, 56f, label, 20f,
            SketchUiKit.TextDim, TextAlignmentOptions.Left);
        SketchUiKit.LabelAt(body, "Value_" + label, ColumnInset + 190f, y, LobbyCodeWidth - 190f, 56f, value, 20f,
            SketchUiKit.TextCream, TextAlignmentOptions.Right);
        SketchUiKit.FillColor(SketchUiKit.MakeAt(body, "Rule_" + label, ColumnInset, y + 55f, LobbyCodeWidth, 2f),
            new Color(1f, 1f, 1f, 0.14f));
    }

    private void RefreshLobby()
    {
        var lobby = _lobby;
        string code = lobby?.CurrentRoomCode;
        if (_connCodeLabel != null) _connCodeLabel.text = string.IsNullOrEmpty(code) ? "----" : code;
        if (_copyBtn != null) _copyBtn.interactable = !string.IsNullOrEmpty(code);
        if (_titleLabel != null) _titleLabel.text = LobbyTitle();

        bool isHost = lobby?.IsHost ?? false;
        if (_connStart != null) _connStart.SetActive(isHost);
        if (_connStartHint != null) _connStartHint.SetActive(!isHost);

        var members = lobby?.Members;
        int count = members?.Count ?? 0;
        int max = lobby?.MaxMembers ?? 0;
        if (_connCountLabel != null) _connCountLabel.text = max > 0 ? $"{count} / {max}" : count.ToString();

        // Open places are drawn too: the host sees at a glance whether anyone is still expected.
        int shown = Mathf.Max(count, Mathf.Min(max, MaxSlots));
        for (int i = 0; i < _memberRows.Count; i++)
        {
            _memberRows[i].SetActive(i < shown);
            if (i >= shown) continue;

            var member = i < count ? members[i] : null;
            if (member == null)
            {
                _memberNames[i].text = "Waiting for a climber";
                _memberNames[i].color = SketchUiKit.TextDim;
                _memberRoles[i].text = "";
                continue;
            }

            _memberNames[i].text = string.IsNullOrEmpty(member.Name) ? "Player" : member.Name;
            _memberNames[i].color = SketchUiKit.TextCream;
            var role = member.IsSelf && member.IsHost ? "YOU / HOST"
                : member.IsHost ? "HOST" : member.IsSelf ? "YOU" : "";
            // Each player tells the lobby whether their game can open its destination; the
            // host should know who would stay behind before pressing start.
            _memberRoles[i].text = !member.WorldUnavailable ? role
                : string.IsNullOrEmpty(role) ? "CAN'T GO" : $"{role} - CAN'T GO";
            _memberRoles[i].color = member.WorldUnavailable ? Refusal : SketchUiKit.TextCream;
        }
    }

    private void OnCreateClicked()
    {
        if (_isConnecting || _isConnected || _worldIssue != null) return;
        var cfg = new HostConfig
        {
            PlayerName = GetLocalPlayerName(),
            LobbyName = !string.IsNullOrEmpty(_autoLobbyName) ? _autoLobbyName : $"{GetLocalPlayerName()}'s climb",
            MaxPlayers = LobbySize,
            Visibility = VisValues[_visIndex],
            Mode = SelectedMode.Mode,
            World = SelectedWorld,
        };
        OnHostRequested?.Invoke(cfg);
    }

    private void OnJoinClicked()
    {
        if (_isConnecting || _isConnected) return;
        string code = _codeInput != null ? _codeInput.text?.Trim().ToUpperInvariant() : "";
        if (string.IsNullOrEmpty(code)) return;
        OnJoinByCodeRequested?.Invoke(code);
    }

    private void OnCopyClicked()
    {
        var code = _lobby.CurrentRoomCode;
        if (string.IsNullOrEmpty(code)) return;
        GUIUtility.systemCopyBuffer = code;
        if (_connCopyLabel != null) _connCopyLabel.text = "COPIED";
        _copyFeedbackSeconds = 1.5f;
    }

    private void AdjustSlots(int d)
    {
        if (_isConnecting || _isConnected || MultiplayerModes.FixesLobbySize(SelectedMode.Mode)) return;
        _slots = Mathf.Clamp(_slots + d, MinSlots, MaxSlots);
        if (_slotsLabel != null) _slotsLabel.text = _slots.ToString();
    }

    private void CycleVisibility(int d)
    {
        if (_isConnecting || _isConnected) return;
        _visIndex = ((_visIndex + d) % VisLabels.Length + VisLabels.Length) % VisLabels.Length;
        if (_visLabel != null) _visLabel.text = VisLabels[_visIndex];
    }

    public void SetStatus(string status, bool connected)
    {
        _statusText = status ?? "";
        _isConnected = connected;
        _isConnecting = false;

        if (connected && _current != Screen.Lobby) SwitchTo(Screen.Lobby);
        else if (!connected && _current == Screen.Lobby) SwitchTo(Screen.Home);

        UpdateStatusLabel();
        UpdateInteractable();
    }

    public void SetConnecting(string status)
    {
        _statusText = status ?? "";
        _isConnecting = true;
        UpdateStatusLabel();
        UpdateInteractable();
    }

    public void SetBrowserLobbies(IReadOnlyList<LobbyEntry> lobbies)
    {
        _lobbies = lobbies;
        _isBrowsing = false;
        if (_refreshLabel != null) _refreshLabel.text = "REFRESH";
        if (_current == Screen.Browse) RenderBrowseRows();
    }

    public void SetCurrentLobbyName(string name)
    {
        _lobbyName = name ?? "";
        if (_current == Screen.Lobby && _titleLabel != null) _titleLabel.text = LobbyTitle();
    }

    public void Tick(float dt)
    {
        if (_quitSaveWarningGo != null)
        {
            TickQuitSaveWarningFocus(dt);
            return;
        }

        if (!_visible) return;
        SketchMotion.Tick(dt);
        HandleShortcuts();
        TrackInputDevice();
        TickSearchingLabel(dt);
        EnsureControllerFocus();
        if (_copyFeedbackSeconds > 0f)
        {
            _copyFeedbackSeconds -= dt;
            if (_copyFeedbackSeconds <= 0f && _connCopyLabel != null) _connCopyLabel.text = "COPY";
        }
        _memberRefreshSeconds -= dt;
        if (_current == Screen.Lobby && _memberRefreshSeconds <= 0f)
        {
            _memberRefreshSeconds = 0.25f;
            RefreshLobby();
        }
    }

    public void OnGUI() { }

    /// <summary>
    /// Escape steps back. Enter only submits the code field, because anywhere else the event
    /// system already submits whatever has focus and would fire twice.
    /// </summary>
    private void HandleShortcuts()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null || _isConnecting) return;

        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            StepBack();
            return;
        }

        if (_current != Screen.Join || _codeInput == null || !_codeInput.isFocused) return;
        if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
            OnJoinClicked();
    }

    /// <summary>Steps back the way the BACK button does, and closes the panel from the
    /// screens that have nowhere to step back to.</summary>
    private void StepBack()
    {
        if (_isConnecting) return;
        if (_current is Screen.Home or Screen.Lobby) Hide();
        else SwitchTo(Screen.Home);
    }

    /// <summary>A search that says nothing for two seconds reads as a panel that has hung.</summary>
    private void TickSearchingLabel(float dt)
    {
        if (!_isBrowsing || _refreshLabel == null)
        {
            _searchDotsSeconds = 0f;
            _searchDots = 0;
            return;
        }

        _searchDotsSeconds += dt;
        if (_searchDotsSeconds < 0.3f) return;
        _searchDotsSeconds = 0f;
        _searchDots = (_searchDots + 1) % 4;
        _refreshLabel.text = "SEARCHING" + new string('.', _searchDots);
    }

    private void EnsureControllerFocus()
    {
        var eventSystem = EventSystem.current;
        if (eventSystem == null || _canvasGo == null) return;
        var selected = eventSystem.currentSelectedGameObject;
        if (selected != null && selected.transform.IsChildOf(_canvasGo.transform)) return;

        if (_focusTarget != null && _focusTarget.IsActive() && _focusTarget.IsInteractable())
        {
            eventSystem.SetSelectedGameObject(_focusTarget.gameObject);
            return;
        }

        foreach (var selectable in _canvasGo.GetComponentsInChildren<Selectable>(true))
        {
            if (selectable != null && selectable.IsActive() && selectable.IsInteractable())
            {
                eventSystem.SetSelectedGameObject(selectable.gameObject);
                return;
            }
        }
    }

    public void DestroyResources()
    {
        _visible = false;
        SketchMotion.Clear();
        _panelRect = null;
        _panelGroup = null;
        _bodyGroup = null;
        _focusTarget = null;
        _quitSaveWarningGo = null;
        _quitSaveWarningFocus = null;
        _quitSaveWarningDismiss = null;
        if (_codeInput != null) _codeDraft = _codeInput.text ?? "";
        if (_canvasGo != null) { _canvasGo.SetActive(false); Object.Destroy(_canvasGo); }
        _canvasGo = null;
        _contentGo = null;
        _statusLabel = null;
        _backKeyLabel = null;
        _backActionLabel = null;
        ClearScreenRefs();
    }

    private void UpdateStatusLabel()
    {
        if (_statusLabel == null) return;
        Color c = _isConnected ? new Color(0.38f, 0.76f, 0.45f, 1f)
            : _isConnecting ? new Color(0.86f, 0.73f, 0.29f, 1f)
            : (_statusText.StartsWith("Failed") || _statusText.StartsWith("Rejected"))
                ? Refusal : SketchUiKit.TextDim;
        _statusLabel.color = c;
        _statusLabel.text = string.IsNullOrEmpty(_statusText) ? "Disconnected" : _statusText;
    }

    private void UpdateInteractable()
    {
        bool enabled = !_isConnecting && !_isConnected;
        if (_codeInput != null) _codeInput.interactable = enabled;
        if (_createBtn != null) _createBtn.interactable = enabled && _worldIssue == null;
        if (_joinBtn != null) _joinBtn.interactable = enabled && !string.IsNullOrWhiteSpace(_codeInput?.text);
        foreach (var button in _navigationButtons) button.interactable = enabled;
        foreach (var button in _settingButtons) button.interactable = enabled;
        bool sizeIsOpen = enabled && !MultiplayerModes.FixesLobbySize(SelectedMode.Mode);
        foreach (var button in _slotButtons) button.interactable = sizeIsOpen;
        foreach (var button in _browseButtons) button.interactable = enabled && !_isBrowsing;
        if (_refreshBtn != null) _refreshBtn.interactable = enabled && !_isBrowsing;
        int pageCount = Math.Max(1, ((_lobbies?.Count ?? 0) + MaxBrowseRows - 1) / MaxBrowseRows);
        if (_previousPage != null) _previousPage.interactable = enabled && !_isBrowsing && _browsePage > 0;
        if (_nextPage != null) _nextPage.interactable = enabled && !_isBrowsing && _browsePage < pageCount - 1;
        if (_createLabel != null) _createLabel.text = _isConnecting ? "CONNECTING..." : "CREATE LOBBY";
        if (_joinLabel != null) _joinLabel.text = _isConnecting ? "CONNECTING..." : "JOIN";
    }

    /// <summary>Dresses an element the caller has already placed as the game's own button.</summary>
    private static Button PrimaryButton(GameObject go, string text, out TextMeshProUGUI label, UnityAction onClick)
    {
        SketchUiKit.Sliced(go, GameUiAssetLibrary.Button, Color.white, raycast: true);
        label = SketchUiKit.Label(go.transform, "Label", text, 20f, SketchUiKit.ButtonText,
            TextAlignmentOptions.Center, logo: true);
        return SketchUiKit.MakeButton(go, onClick);
    }

    /// <summary>The quieter button, for what is not the point of the screen: back, copy, leave.</summary>
    private static Button SecondaryButton(GameObject go, string text, out TextMeshProUGUI label, UnityAction onClick)
    {
        SketchUiKit.Sliced(go, GameUiAssetLibrary.RowBg, SketchUiKit.RowTint, raycast: true);
        label = SketchUiKit.Label(go.transform, "Label", text, 18f, SketchUiKit.TextCream,
            TextAlignmentOptions.Center, logo: true);
        return SketchUiKit.MakeButton(go, onClick);
    }

    private void BackButton(Transform parent, float x, float y, float width)
        => _navigationButtons.Add(SecondaryButton(SketchUiKit.MakeAt(parent, "Back", x, y, width, 72f),
            "BACK", out _, (UnityAction)(() => SwitchTo(Screen.Home))));

    /// <summary>
    /// A row chosen as a whole. The game's cursor bar is its feedback, so the button's own
    /// highlight is switched off and everything on the row turns dark while the bar is under it.
    /// </summary>
    private static Button CursorButton(GameObject row, Action onClick, params Graphic[] content)
    {
        var button = SketchUiKit.MakeButton(row, (UnityAction)(() => onClick()));
        var colors = button.colors;
        colors.highlightedColor = colors.selectedColor = colors.pressedColor = Color.white;
        button.colors = colors;

        SketchMotion.CursorRow(row);
        foreach (var graphic in content) SketchMotion.Accent(row, graphic, SketchUiKit.ButtonText);
        return button;
    }

    private static TextMeshProUGUI SectionLabel(Transform parent, float x, float width, string text,
        TextAlignmentOptions align)
        => SketchUiKit.LabelAt(parent, "Section", x, SectionTop, width, 24f, text, 17f, SketchUiKit.TextDim, align);

    private void ClearScreenRefs()
    {
        _codeInput = null;
        _slotsLabel = null; _visLabel = null; _createLabel = null; _joinLabel = null; _refreshLabel = null;
        _worldLabel = null; _worldNote = null;
        _worldIssue = null;
        _createModes = null; _createSettings = null;
        _createBtn = null; _joinBtn = null; _browseList = null; _browseEmpty = null;
        _connCodeLabel = null; _connCountLabel = null; _connCopyLabel = null;
        _titleLabel = null; _titleInfo = null; _pageLabel = null;
        _refreshBtn = null; _previousPage = null; _nextPage = null; _copyBtn = null;
        _browseButtons.Clear(); _navigationButtons.Clear(); _settingButtons.Clear(); _slotButtons.Clear();
        _memberRows.Clear(); _memberNames.Clear(); _memberRoles.Clear(); _modeToggles.Clear();
        _copyFeedbackSeconds = 0f;
        _connStart = null; _connStartHint = null;
    }

    private static void DestroyChildren(Transform parent)
    {
        if (parent == null) return;
        var kids = new List<GameObject>();
        for (int i = 0; i < parent.childCount; i++) kids.Add(parent.GetChild(i).gameObject);
        foreach (var go in kids) { go.SetActive(false); Object.Destroy(go); }
    }

    private string GetLocalPlayerName()
    {
        var n = _lobby.LocalPersonaName;
        if (string.IsNullOrEmpty(n)) n = ModConfig.PlayerName?.Value;
        return string.IsNullOrEmpty(n) ? "Player" : n;
    }
}
