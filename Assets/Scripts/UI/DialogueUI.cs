using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static UIStyle; // Les peces comunes de la interfície (com el Quest Tracker)

// Quadre de diàleg, a baix al mig: qui parla i què diu, pantalla a pantalla, amb l'estil del Quest Tracker.
// El text surt lletra a lletra. Mentre el quadre és obert, l'aranya no es mou (i es gira cap a qui li parla): E o Espai
// (X o A al comandament) fan sortir tota la frase de cop i, si ja hi és, passen a la pantalla següent. En acabar, es crida
// el que s'hagi demanat (per exemple, activar la missió). Es crea sol el primer cop que algú parla
public class DialogueUI : MonoBehaviour
{
    // Mides en una pantalla de 1920x1080 (el llenç s'escala amb la pantalla)
    private const float BoxWidth = 1040f;
    private const float BottomMargin = 44f;   // Distància a la vora de baix de la pantalla
    private const float Padding = 24f;
    private const float IconSize = 48f;
    private const float TextX = 92f;          // Els textos comencen a la dreta de la icona
    private const float CaptionHeight = 22f;  // El nom de qui parla
    private const float HintHeight = 22f;     // «E  Continuar»
    private const float MinHeight = 128f;
    private const float CharactersPerSecond = 45f;
    private const float FadeTime = 0.18f;
    private const float FaceDistance = 8f;     // Més a prop d'això, l'aranya es gira cap a qui li parla
    private const float TurnSpeed = 540f;      // Graus per segon

    private static DialogueUI instance;

    private InputReader inputReader;
    private CanvasGroup group;
    private RectTransform box;
    private TextMeshProUGUI initialText;
    private TextMeshProUGUI captionText;
    private TextMeshProUGUI lineText;
    private TextMeshProUGUI hintText;

    private readonly List<string> pages = new List<string>();
    private string speaker = "";
    private int page;
    private float shownCharacters;
    private int totalCharacters;
    private float boxHeight = -1f;
    private float targetHeight;
    private Action onFinished;
    private NPCAnimator speakerAnimator;
    private bool open;
    private bool blocking;
    private Rigidbody spiderBody;
    private Quaternion spiderTurn;
    private bool turning;

    public static bool IsOpen => instance != null && instance.open;

    // Per a les proves
    public static string Speaker => IsOpen ? instance.speaker : "";
    public static int Page => IsOpen ? instance.page : -1;
    public static int PageCount => IsOpen ? instance.pages.Count : 0;
    public static string PageText => IsOpen ? instance.pages[instance.page] : "";
    public static bool IsTyping => IsOpen && instance.shownCharacters < instance.totalCharacters;
    public static float Alpha => instance != null ? instance.group.alpha : 0f;

    // Obre una conversa: qui parla, què diu (una pantalla per element), qui és (fa un saltet a cada pantalla) i què passa en acabar.
    // Si ja n'hi ha una d'oberta no se n'obre cap altra, i torna fals
    public static bool Show(string speakerName, IList<string> lines, Transform speakerTransform, InputReader input, Action finished)
    {
        if (IsOpen || lines == null) return false;

        List<string> texts = new List<string>();
        foreach (string line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line)) texts.Add(line.Trim());
        }
        if (texts.Count == 0) return false;

        if (instance == null) instance = new GameObject("Dialeg").AddComponent<DialogueUI>();
        instance.Open(speakerName, texts, speakerTransform, input, finished);
        return true;
    }

    // Un text de l'Inspector en pantalles: una per línia
    public static List<string> SplitPages(string text)
    {
        List<string> result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (string line in text.Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line)) result.Add(line.Trim());
        }
        return result;
    }

    void Awake()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 8; // Per sobre del HUD, del Quest Tracker i de la fletxa de l'objectiu, i per sota dels menús
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        // El quadre és com els avisos del Quest Tracker: fosc, arrodonit i amb una icona groga a l'esquerra
        box = NewRect("Quadre", transform);
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 0f);
        box.pivot = new Vector2(0.5f, 0f);
        box.anchoredPosition = new Vector2(0f, BottomMargin);
        box.sizeDelta = new Vector2(BoxWidth, MinHeight);
        Image background = box.gameObject.AddComponent<Image>();
        SetRounded(background, UIStyle.Notice, 16f);

        // La inicial de qui parla, en fosc dins d'un cercle groc
        Image icon = NewImage("Icona", box, CircleSprite(), UIStyle.Gold);
        Place(icon.rectTransform, Padding, -Padding, IconSize, IconSize);
        initialText = NewText("Inicial", icon.transform, 26f, FontStyles.Bold, UIStyle.Dark, TextAlignmentOptions.Center);
        initialText.textWrappingMode = TextWrappingModes.NoWrap;
        Place(initialText.rectTransform, 0f, 0f, IconSize, IconSize);

        // El nom, en groc i amb les lletres separades, com «NOVA MISSIÓ» als avisos
        captionText = NewText("Nom", box, 16f, FontStyles.Bold, UIStyle.Gold);
        captionText.characterSpacing = 6f;
        captionText.textWrappingMode = TextWrappingModes.NoWrap;

        lineText = NewText("Text", box, 27f, FontStyles.Normal, UIStyle.Text);

        // A baix a la dreta, la tecla per continuar
        hintText = NewText("Tecla", box, 17f, FontStyles.Normal, UIStyle.Subtle, TextAlignmentOptions.BottomRight);
        hintText.textWrappingMode = TextWrappingModes.NoWrap;
        RectTransform hint = hintText.rectTransform;
        hint.anchorMin = hint.anchorMax = new Vector2(1f, 0f);
        hint.pivot = new Vector2(1f, 0f);
        hint.anchoredPosition = new Vector2(-Padding, Padding - 8f);
        hint.sizeDelta = new Vector2(300f, HintHeight);
    }

    private void Open(string speakerName, List<string> texts, Transform speakerTransform, InputReader input, Action finished)
    {
        if (inputReader != null) inputReader.dialogueNextEvent -= Next;
        if (input != null) inputReader = input;
        if (inputReader == null) inputReader = FindInputReader();

        speaker = speakerName ?? "";
        pages.Clear();
        pages.AddRange(texts);
        onFinished = finished;
        speakerAnimator = speakerTransform != null ? speakerTransform.GetComponent<NPCAnimator>() : null;

        captionText.text = speaker.ToUpperInvariant();
        initialText.text = speaker.Length > 0 ? char.ToUpperInvariant(speaker[0]).ToString() : "!";

        open = true;
        if (inputReader != null)
        {
            inputReader.dialogueNextEvent += Next;
            if (!blocking)
            {
                inputReader.SetGameplayBlocked(true);
                blocking = true;
            }
        }
        FaceSpeaker(speakerTransform);
        ShowPage(0);
    }

    // En començar a parlar, l'aranya es gira cap a qui li parla (si és a prop i no està escalant)
    private void FaceSpeaker(Transform speakerTransform)
    {
        turning = false;
        GameObject spider = speakerTransform != null ? GameObject.FindGameObjectWithTag("Player") : null;
        if (spider == null) return;
        SpiderClimbing climbing = spider.GetComponent<SpiderClimbing>();
        if (climbing != null && climbing.IsClimbing) return;

        Vector3 toSpeaker = speakerTransform.position - spider.transform.position;
        toSpeaker.y = 0f;
        if (toSpeaker.sqrMagnitude < 0.01f || toSpeaker.sqrMagnitude > FaceDistance * FaceDistance) return;

        spiderBody = spider.GetComponent<Rigidbody>();
        spiderTurn = Quaternion.LookRotation(toSpeaker.normalized, Vector3.up);
        turning = spiderBody != null;
    }

    void FixedUpdate()
    {
        if (!open || !turning || spiderBody == null) return;
        spiderBody.MoveRotation(Quaternion.RotateTowards(spiderBody.rotation, spiderTurn, TurnSpeed * Time.fixedDeltaTime));
        if (Quaternion.Angle(spiderBody.rotation, spiderTurn) < 0.5f) turning = false;
    }

    private void ShowPage(int index)
    {
        page = index;
        lineText.text = pages[page];
        lineText.maxVisibleCharacters = 0;
        lineText.ForceMeshUpdate();
        totalCharacters = lineText.textInfo.characterCount;
        shownCharacters = 0f;

        string action = page + 1 < pages.Count ? "Continuar" : "Tancar";
        hintText.text = $"<b><color=#{ColorUtility.ToHtmlStringRGB(UIStyle.Text)}>{KeyName()}</color></b>   {action}";

        // L'alçada del quadre es fa amb tota la frase, perquè no creixi mentre surten les lletres
        float textWidth = BoxWidth - TextX - Padding;
        float textHeight = lineText.GetPreferredValues(pages[page], textWidth, 0f).y;
        Place(captionText.rectTransform, TextX, -Padding + 1f, textWidth, CaptionHeight);
        Place(lineText.rectTransform, TextX, -(Padding + CaptionHeight + 4f), textWidth, textHeight);
        targetHeight = Mathf.Max(MinHeight, Padding + CaptionHeight + 4f + textHeight + 10f + HintHeight + Padding - 8f);
        if (boxHeight < 0f || group.alpha < 0.01f) boxHeight = targetHeight;

        // Qui parla fa un saltet i se sent el so de parlar
        if (speakerAnimator != null) speakerAnimator.Talk();
        AudioManager.Play("talk");
    }

    // E o Espai: la primera vegada fa sortir tota la frase; si ja hi és, passa a la pantalla següent o tanca
    private void Next()
    {
        if (!open || Time.timeScale == 0f) return;

        if (shownCharacters < totalCharacters)
        {
            shownCharacters = totalCharacters;
            lineText.maxVisibleCharacters = totalCharacters;
            return;
        }

        if (page + 1 < pages.Count) ShowPage(page + 1);
        else Close();
    }

    private void Close()
    {
        open = false;
        if (inputReader != null) inputReader.dialogueNextEvent -= Next;
        speakerAnimator = null;

        Action finished = onFinished;
        onFinished = null;
        try
        {
            finished?.Invoke();
        }
        finally
        {
            // Si en acabar en comença una altra (per exemple, el final de la història), el joc continua bloquejat
            if (!open) ReleaseBlock();
        }
    }

    private void ReleaseBlock()
    {
        if (!blocking) return;
        blocking = false;
        if (inputReader != null) inputReader.SetGameplayBlocked(false);
    }

    void Update()
    {
        // Amb el joc aturat (pausa o victòria) no es veu ni avança
        bool visible = open && Time.timeScale > 0f;
        group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime / FadeTime);
        if (!open) return;

        if (shownCharacters < totalCharacters)
        {
            shownCharacters = Mathf.Min(totalCharacters, shownCharacters + CharactersPerSecond * Time.deltaTime);
            lineText.maxVisibleCharacters = Mathf.FloorToInt(shownCharacters);
        }

        // La tecla batega quan ja es pot continuar
        bool typing = shownCharacters < totalCharacters;
        hintText.alpha = typing ? 0.35f : 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 4f);

        boxHeight = Mathf.Lerp(boxHeight, targetHeight, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
        box.sizeDelta = new Vector2(BoxWidth, boxHeight);
    }

    void OnDestroy()
    {
        // Si es canvia d'escena amb un diàleg obert, l'aranya no es pot quedar bloquejada
        if (inputReader != null) inputReader.dialogueNextEvent -= Next;
        ReleaseBlock();
        if (instance == this) instance = null;
    }

    // La tecla que es mostra: E amb el teclat, X amb el comandament (les mateixes que per parlar)
    private static string KeyName()
    {
        Gamepad gamepad = Gamepad.current;
        Keyboard keyboard = Keyboard.current;
        bool usingGamepad = gamepad != null && (keyboard == null || gamepad.lastUpdateTime > keyboard.lastUpdateTime);
        return usingGamepad ? "X" : "E";
    }

    private static InputReader FindInputReader()
    {
        InputReader[] readers = Resources.FindObjectsOfTypeAll<InputReader>();
        return readers.Length > 0 ? readers[0] : null;
    }
}
