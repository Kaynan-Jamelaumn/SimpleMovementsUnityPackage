using System;
using System.Collections.Generic;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The NPC's conversation window: portrait, name and title, what the NPC says, and either its options (Trade, Talk...,
/// Goodbye) or a Continue button while reading dialogue lines. Built from code when the NPC has no Dialogue Window
/// Prefab; a prefab of your own needs this component with its fields assigned - every field is optional, and the option
/// buttons are copies of <see cref="optionButtonTemplate"/> (or generated).
/// <para>The generated window has the warm look of the shop and the Runebound windows (<see cref="RuneUI"/>): a framed
/// card at the bottom of the screen that settles in when it opens, the portrait in a sunken frame, the name in gold
/// small capitals, the options as rows with a gold arrow that light up under the pointer, and Continue as the main
/// button.</para>
/// </summary>
[DisallowMultipleComponent]
public class NPCDialogueWindow : NPCWindow
{
    [SerializeField] private Image portrait;
    [Tooltip("Hidden when the NPC has no portrait (empty = the portrait image itself is hidden).")]
    [SerializeField] private GameObject portraitFrame;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI bodyText;
    [Tooltip("Parent of the option buttons.")]
    [SerializeField] private RectTransform optionsContainer;
    [Tooltip("Button copied for each option (a child Text Mesh Pro label is set). Empty = generated buttons.")]
    [SerializeField] private Button optionButtonTemplate;
    [SerializeField] private Button continueButton;
    [Tooltip("Optional: shown and hidden with the Continue button (the row that holds it).")]
    [SerializeField] private GameObject continueRow;
    [SerializeField] private Button closeButton;
    [Tooltip("Text of the option that ends the conversation.")]
    [SerializeField] private string goodbyeLabel = "Goodbye";
    [Tooltip("Text of the Continue button while more lines follow.")]
    [SerializeField] private string continueLabel = "Continue  ►";
    [Tooltip("Text of the Continue button on the last line.")]
    [SerializeField] private string doneLabel = "Done";

    private readonly List<Button> optionButtons = new List<Button>();
    private IReadOnlyList<string> lines;
    private int lineIndex;
    private Action linesFinished;
    private bool showingLines;

    /// <summary>The dialogue window for <paramref name="session"/>'s canvas (made once per canvas and prefab).</summary>
    public static NPCDialogueWindow For(NPCInteractionSession session, NPCDialogueWindow prefab)
    {
        NPCDialogueWindow w = NPCWindowCache.Get(session.Canvas, prefab, null, Create);
        w.WireButtons();
        return w;
    }

    /// <summary>Hides the dialogue window shown for <paramref name="session"/> (if any).</summary>
    public static void HideFor(NPCInteractionSession session)
    {
        if (session?.Npc == null)
            return;
        NPCDialogueWindow w = NPCWindowCache.TryGet(session.Canvas, session.Npc.DialogueWindowPrefab, null);
        if (w != null && ReferenceEquals(w.Session, session))
            w.Unbind();
    }

    /// <summary>Shows the NPC's greeting and its options; <paramref name="pick"/> is called with the chosen option.</summary>
    public void ShowMenu(NPCInteractionSession session, string text, IReadOnlyList<NPCBehaviour> options, Action<NPCBehaviour> pick)
    {
        Bind(session);
        showingLines = false;
        lines = null;
        linesFinished = null;
        FillHeader(session.Npc);
        SetBody(string.IsNullOrWhiteSpace(text) ? "" : text);
        ClearOptions();
        if (options != null)
            foreach (NPCBehaviour b in options)
            {
                if (b == null) continue;
                NPCBehaviour option = b;
                bool available = option.IsAvailable(session, out string reason);
                // The reason in smaller, fainter letters (whatever the label's colour).
                string label = available || string.IsNullOrEmpty(reason) ? option.OptionLabel : $"{option.OptionLabel}  <size=80%><alpha=#AA>({reason})</size>";
                AddOption(label, () => pick?.Invoke(option), available);
            }
        AddOption(goodbyeLabel, RequestClose, true);
        SetContinueVisible(false);
        Relayout();
    }

    /// <summary>Shows <paramref name="dialogueLines"/> one after another (Continue / Enter / Space), then calls <paramref name="finished"/>.</summary>
    public void ShowLines(NPCInteractionSession session, IReadOnlyList<string> dialogueLines, Action finished)
    {
        Bind(session);
        FillHeader(session.Npc);
        ClearOptions();
        lines = dialogueLines;
        lineIndex = 0;
        linesFinished = finished;
        showingLines = true;
        ShowLine();
    }

    private void ShowLine()
    {
        if (lines == null || lineIndex >= lines.Count)
        {
            showingLines = false;
            Action done = linesFinished;
            linesFinished = null;
            done?.Invoke();
            return;
        }
        SetBody(lines[lineIndex]);
        if (continueButton != null)
        {
            SetContinueVisible(true);
            bool last = lineIndex >= lines.Count - 1;
            TextMeshProUGUI label = continueButton.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
                label.text = last ? doneLabel : continueLabel;
            if (continueButton is RuneButton generated && generated.icon != null)
                generated.icon.sprite = RuneUIArt.Icon(last ? RuneIcon.Check : RuneIcon.ChevronRight);
        }
        Relayout();
    }

    /// <summary>Next line (Continue button, Enter, Space, gamepad A).</summary>
    public void Continue()
    {
        if (!showingLines)
            return;
        lineIndex++;
        ShowLine();
    }

    public override void RequestClose()
    {
        NPCInteractionSession s = Session;
        if (s != null && s.ActiveBehaviour != null && showingLines)
        {
            showingLines = false; // reading lines of an option: the option is finished (back to the menu or the end)
            s.BehaviourFinished(s.ActiveBehaviour);
            return;
        }
        base.RequestClose();
    }

    protected override void Update()
    {
        base.Update();
        if (Session == null || !showingLines)
            return;
        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;
        if ((kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) ||
            (pad != null && pad.buttonSouth.wasPressedThisFrame))
            Continue();
    }

    protected override void OnUnbound()
    {
        showingLines = false;
        lines = null;
        linesFinished = null;
    }

    // ------------------------------------------------------------------ parts
    private void FillHeader(NPC npc)
    {
        if (npc == null)
            return;
        if (nameText != null) nameText.text = npc.DisplayName;
        if (titleText != null)
        {
            titleText.text = npc.Title ?? "";
            titleText.gameObject.SetActive(!string.IsNullOrWhiteSpace(npc.Title));
        }
        if (portrait != null)
        {
            portrait.sprite = npc.Portrait;
            (portraitFrame != null ? portraitFrame : portrait.gameObject).SetActive(npc.Portrait != null);
        }
    }

    private void SetBody(string text)
    {
        if (bodyText == null)
            return;
        bodyText.text = text ?? "";
        bodyText.gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    private void SetContinueVisible(bool visible)
    {
        if (continueButton != null)
            continueButton.gameObject.SetActive(visible);
        if (continueRow != null)
            continueRow.SetActive(visible);
    }

    private void ClearOptions()
    {
        foreach (Button b in optionButtons)
            if (b != null)
                Destroy(b.gameObject);
        optionButtons.Clear();
    }

    private void AddOption(string label, UnityEngine.Events.UnityAction onClick, bool interactable)
    {
        if (optionsContainer == null)
            return;
        Button button;
        if (optionButtonTemplate != null)
        {
            button = Instantiate(optionButtonTemplate, optionsContainer, false);
            button.gameObject.SetActive(true);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(onClick);
            TextMeshProUGUI t = button.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) t.text = label;
        }
        else
        {
            // A row that lights up under the pointer: a gold arrow, then the option.
            RuneButton row = RuneUI.Row(optionsContainer, 40f, onClick);
            row.name = "Option";
            Image arrow = RuneUI.Icon(row.face, RuneIcon.ChevronRight, interactable ? RuneUI.Accent : RuneUI.A(RuneUI.Accent, 0.35f), 14f);
            arrow.name = "Arrow";
            TextMeshProUGUI t = RuneUI.Label(row.face, label, 17f, RuneUI.Text);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(t, -1f, 28f, 1f);
            row.label = t;
            row.Refresh();
            button = row;
        }
        button.interactable = interactable;
        optionButtons.Add(button);
    }

    private void Relayout()
    {
        var rt = (RectTransform)transform;
        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
    }

    private bool wired;

    private void WireButtons()
    {
        if (wired)
            return;
        wired = true;
        if (optionButtonTemplate != null)
            optionButtonTemplate.gameObject.SetActive(false);
        if (continueButton != null)
        {
            continueButton.onClick.AddListener(Continue);
            SetContinueVisible(false);
        }
        if (closeButton != null)
            closeButton.onClick.AddListener(RequestClose);
    }

    /// <summary>Builds the default window under <paramref name="parent"/> (bottom centre of the screen).</summary>
    public static NPCDialogueWindow Create(Transform parent)
    {
        RectTransform rt = InventoryUIFactory.Rect("NPCDialogueWindow", parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 60f);
        rt.sizeDelta = new Vector2(820f, 0f);
        InventoryUIFactory.Vertical(rt.gameObject, 0, 0f, true); // as tall as the sheet's content
        var w = rt.gameObject.AddComponent<NPCDialogueWindow>();

        // Everything sits on a sheet that settles in when the window opens (a slight grow and a fade).
        RectTransform sheet = InventoryUIFactory.Rect("Sheet", rt);
        CanvasGroup fade = sheet.gameObject.AddComponent<CanvasGroup>();
        RuneWindowMotion motion = rt.gameObject.AddComponent<RuneWindowMotion>();
        motion.sheet = sheet;
        motion.fade = fade;
        motion.playOnEnable = true;

        // A soft shadow, the warm body with a fine grain and a sheen along its top, and the double gold frame.
        float inset = RuneArtPixels.ShadowInset;
        Image shadow = Decor(RuneUI.Img("Shadow", sheet, RuneUIArt.Shadow, new Color(0f, 0f, 0f, 0.55f), Image.Type.Sliced));
        UITheme.Place(shadow.rectTransform, Vector2.zero, Vector2.one, new Vector2(-inset, -inset - 8f), new Vector2(inset, inset - 8f));
        Image body = Decor(RuneUI.Rounded("Body", sheet, RuneUI.Base, RuneUI.RadiusWindow));
        body.raycastTarget = true; // clicks on the window never fall through to the world
        InventoryUIFactory.Stretch(body.rectTransform);
        Image grain = Decor(RuneUI.Img("Grain", sheet, RuneUIArt.Grain, new Color(1f, 0.95f, 0.85f, 0.035f), Image.Type.Tiled));
        InventoryUIFactory.Stretch(grain.rectTransform, 6f, 6f);
        Image sheen = Decor(RuneUI.Img("Sheen", sheet, RuneUIArt.Sheen, RuneUI.A(RuneUI.Accent, 0.07f)));
        UITheme.Place(sheen.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(3f, -120f), new Vector2(-3f, -3f));
        Image frame = Decor(RuneUI.Img("Frame", sheet, RuneUIArt.Frame, RuneUI.A(RuneUI.Line, 0.5f), Image.Type.Sliced));
        InventoryUIFactory.Stretch(frame.rectTransform, 8f, 8f);

        VerticalLayoutGroup v = InventoryUIFactory.Vertical(sheet.gameObject, 0, 10f, false);
        v.padding = new RectOffset(28, 28, 22, 24);

        // Header: the portrait in a sunken frame, the name (gold small capitals) and title, close.
        RectTransform header = UITheme.Row("Header", sheet, 64f, 14f);
        HorizontalLayoutGroup hh = header.GetComponent<HorizontalLayoutGroup>();
        hh.childForceExpandHeight = false;
        hh.childAlignment = TextAnchor.MiddleLeft;
        Image well = RuneUI.Rounded("PortraitFrame", header, RuneUI.Sunken, 12);
        InventoryUIFactory.Size(well, 64f, 64f, 0f);
        w.portrait = RuneUI.Img("Portrait", well.transform, null, Color.white);
        w.portrait.preserveAspect = true;
        InventoryUIFactory.Stretch(w.portrait.rectTransform, 4f, 4f);
        RuneUI.OutlineOver(well.transform, RuneUI.A(RuneUI.Accent, 0.4f), 12);
        w.portraitFrame = well.gameObject;
        RectTransform names = UITheme.Column("Names", header, 0, 0f);
        names.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        InventoryUIFactory.Size(names, -1f, 64f, 1f);
        w.nameText = RuneUI.Label(names, "NPC", 24f, RuneUI.Accent, FontStyles.SmallCaps | FontStyles.Bold);
        w.nameText.name = "Name";
        w.nameText.characterSpacing = 2f;
        w.nameText.textWrappingMode = TextWrappingModes.NoWrap;
        w.nameText.overflowMode = TextOverflowModes.Ellipsis;
        InventoryUIFactory.Size(w.nameText, -1f, 30f, 1f);
        RuneUI.Glow(w.nameText, RuneUI.A(RuneUI.Amber, 0.55f));
        w.titleText = RuneUI.Label(names, "", 15f, RuneUI.Muted, FontStyles.Italic);
        w.titleText.name = "Title";
        w.titleText.textWrappingMode = TextWrappingModes.NoWrap;
        w.titleText.overflowMode = TextOverflowModes.Ellipsis;
        InventoryUIFactory.Size(w.titleText, -1f, 20f, 1f);
        RuneButton close = RuneUI.IconButton(header, RuneIcon.Close, null, false, 36f);
        close.name = "Close";
        w.closeButton = close;

        RuneUI.Divider(sheet, false, 14f);

        // What the NPC says, then its options.
        w.bodyText = RuneUI.Paragraph(sheet, "", 19f, RuneUI.Text);
        w.bodyText.name = "Speech";
        RectTransform options = UITheme.Column("Options", sheet, 0, 6f);
        options.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 0, 4, 0);
        w.optionsContainer = options;

        // Footer: Continue (the arrow after the word; a check on the last line), shown while reading lines.
        RectTransform footer = UITheme.Row("Footer", sheet, 42f, 8f);
        HorizontalLayoutGroup fh = footer.GetComponent<HorizontalLayoutGroup>();
        fh.childForceExpandHeight = false;
        fh.childAlignment = TextAnchor.MiddleRight;
        UITheme.Spacer(footer);
        RuneButton next = RuneUI.Button(footer, "Continue", null, RuneButtonKind.Primary, false, 190f, 42f, RuneIcon.ChevronRight);
        next.name = "Continue";
        if (next.icon != null) next.icon.transform.SetAsLastSibling();
        w.continueButton = next;
        w.continueRow = footer.gameObject;
        w.continueLabel = "Continue";
        rt.gameObject.SetActive(false);
        return w;
    }

    /// <summary>Takes a decoration out of the layout (it is placed by hand).</summary>
    private static Image Decor(Image img)
    {
        img.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        return img;
    }
}
