using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// What all books have in common: fonts, sizes, sounds, keys and how fast a page turns. The one that is used is the asset
/// <c>Resources/ReadableBooks/Book Style</c>; without it everything has its default.
/// </summary>
[CreateAssetMenu(fileName = "Book Style", menuName = "SimpleMovements/Book Style", order = 41)]
public class BookStyle : ScriptableObject
{
    public const string ResourcesPath = "ReadableBooks/Book Style";

    [Header("Fonts (.ttf or .otf files; TextMeshPro font assets below win)")]
    [Tooltip("The writing in books.")]
    [SerializeField] private Font bookFont;
    [Tooltip("The writing in letters and notes.")]
    [SerializeField] private Font letterFont;
    [Tooltip("Titles, headings and the big first letter.")]
    [SerializeField] private Font titleFont;
    [SerializeField] private TMP_FontAsset bookFontAsset;
    [SerializeField] private TMP_FontAsset letterFontAsset;
    [SerializeField] private TMP_FontAsset titleFontAsset;

    [Header("Writing")]
    [SerializeField, Range(16f, 48f)] private float bookTextSize = 29f;
    [SerializeField, Range(16f, 48f)] private float letterTextSize = 30f;
    [Tooltip("Extra space between lines (hundredths of the text size).")]
    [SerializeField, Range(-40f, 60f)] private float lineSpacing = 0f;
    [Tooltip("Extra space between paragraphs (hundredths of the text size).")]
    [SerializeField, Range(0f, 150f)] private float paragraphSpacing = 32f;

    [Header("Movement")]
    [SerializeField, Range(0.15f, 2f)] private float turnSeconds = 0.68f;
    [SerializeField, Range(0.15f, 2f)] private float openSeconds = 0.8f;
    [Tooltip("What lies between the book and the game.")]
    [SerializeField] private Color background = new Color(0.02f, 0.015f, 0.01f, 0.62f);

    [Header("While reading")]
    [Tooltip("The movement keys do not walk while a book is open (the game itself goes on).")]
    [SerializeField] private bool holdStill = true;
    [Tooltip("The book is put away when its reader is hurt.")]
    [SerializeField] private bool closeWhenHurt = true;
    [Tooltip("Show the keys below the book.")]
    [SerializeField] private bool showKeys = true;

    [Header("Sounds")]
    [SerializeField] private AudioClip[] pageSounds = new AudioClip[0];
    [SerializeField] private AudioClip openSound;
    [SerializeField] private AudioClip closeSound;
    [SerializeField] private AudioClip letterSound;
    [SerializeField, Range(0f, 1f)] private float volume = 0.8f;

    [Header("Keys (players can change them in Settings ▸ Key Bindings)")]
    [SerializeField] private string[] nextPageKeys = { "<Keyboard>/d", "<Keyboard>/rightArrow", "<Gamepad>/rightShoulder", "<Gamepad>/dpad/right" };
    [SerializeField] private string[] previousPageKeys = { "<Keyboard>/a", "<Keyboard>/leftArrow", "<Gamepad>/leftShoulder", "<Gamepad>/dpad/left" };
    [SerializeField] private string[] takeKeys = { "<Keyboard>/e", "<Gamepad>/buttonWest" };
    [SerializeField] private string[] closeKeys = { "<Keyboard>/tab", "<Gamepad>/buttonEast" };

    public float BookTextSize => bookTextSize;
    public float LetterTextSize => letterTextSize;
    public float LineSpacing => lineSpacing;
    public float ParagraphSpacing => paragraphSpacing;
    public float TurnSeconds => Mathf.Max(0.05f, turnSeconds);
    public float OpenSeconds => Mathf.Max(0.05f, openSeconds);
    public Color Background => background;
    public bool HoldStill => holdStill;
    public bool CloseWhenHurt => closeWhenHurt;
    public bool ShowKeys => showKeys;
    public AudioClip OpenSound => openSound;
    public AudioClip CloseSound => closeSound;
    public AudioClip LetterSound => letterSound;
    public float Volume => volume;
    public IList<string> NextPageKeys => nextPageKeys;
    public IList<string> PreviousPageKeys => previousPageKeys;
    public IList<string> TakeKeys => takeKeys;
    public IList<string> CloseKeys => closeKeys;

    public AudioClip PageSound => pageSounds != null && pageSounds.Length > 0 ? pageSounds[UnityEngine.Random.Range(0, pageSounds.Length)] : null;

    // ------------------------------------------------------------------ the one in use
    private static BookStyle current;
    private static readonly Dictionary<Font, TMP_FontAsset> made = new Dictionary<Font, TMP_FontAsset>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        current = null;
        made.Clear();
    }

    /// <summary>The style in use (never null). Set it to give the game another one.</summary>
    public static BookStyle Current
    {
        get
        {
            if (current == null) current = Resources.Load<BookStyle>(ResourcesPath);
            if (current == null)
            {
                current = CreateInstance<BookStyle>();
                current.name = "Book Style (default)";
            }
            return current;
        }
        set => current = value;
    }

    /// <summary>The font of a book's or a letter's text.</summary>
    public TMP_FontAsset TextFont(BookSO book)
    {
        if (book != null && book.Font != null) return book.Font;
        bool letter = book != null && book.IsLetter;
        TMP_FontAsset f = letter ? FontAsset(letterFontAsset, letterFont) : FontAsset(bookFontAsset, bookFont);
        return f != null ? f : TMP_Settings.defaultFontAsset;
    }

    /// <summary>The font of its title and headings.</summary>
    public TMP_FontAsset TitleFont(BookSO book)
    {
        if (book != null && book.TitleFont != null) return book.TitleFont;
        TMP_FontAsset f = FontAsset(titleFontAsset, titleFont);
        return f != null ? f : TextFont(book);
    }

    private static TMP_FontAsset FontAsset(TMP_FontAsset asset, Font font)
    {
        if (asset != null) return asset;
        if (font == null) return null;
        if (made.TryGetValue(font, out TMP_FontAsset f) && f != null) return f;
        try
        {
            f = TMP_FontAsset.CreateFontAsset(font); // fills itself with the letters that are needed
            if (f != null) f.name = "Book " + font.name;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Books] The font '{font.name}' could not be used ({e.Message}): the default font is used. Is Include Font Data on in its import settings?", font);
            f = null;
        }
        made[font] = f;
        return f;
    }
}
