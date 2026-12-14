using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// L'estil de tota la interfície: els colors i les formes que comparteixen el Quest Tracker, els avisos, el quadre de diàleg i els menús,
// perquè tot tingui el mateix aspecte. La lletra és la mateixa a tot arreu: la de TextMesh Pro per defecte (LiberationSans).
// Els menús es construeixen a l'escena amb Tools > TFG > Construir menús: si es canvia algun color d'aquí, cal tornar-los a construir
public static class UIStyle
{
    // Fons
    public static readonly Color Panel = new Color(0.07f, 0.09f, 0.11f, 0.88f);      // Panell de les missions i targetes dels menús, una mica transparents
    public static readonly Color Notice = new Color(0.07f, 0.09f, 0.11f, 0.93f);     // Avisos de dalt al mig: més opacs, perquè surten sobre el joc
    public static readonly Color Dim = new Color(0f, 0f, 0f, 0.55f);                  // Fons enfosquit de darrere dels menús
    public static readonly Color Line = new Color(1f, 1f, 1f, 0.12f);                 // Ratlla de sota dels títols
    public static readonly Color Track = new Color(1f, 1f, 1f, 0.16f);                // Fons de les barres, dels controls lliscants i de les caselles
    public static readonly Color TrackHover = new Color(1f, 1f, 1f, 0.3f);
    public static readonly Color ButtonIdle = new Color(0.17f, 0.2f, 0.23f, 1f);
    public static readonly Color ButtonHover = new Color(0.3f, 0.34f, 0.39f, 1f);     // Pestanyes quan el ratolí hi passa per sobre

    // Text
    public static readonly Color Text = new Color(0.96f, 0.96f, 0.96f, 1f);
    public static readonly Color Subtle = new Color(0.72f, 0.76f, 0.8f, 1f);          // Text secundari
    public static readonly Color Inactive = new Color(0.55f, 0.6f, 0.65f, 1f);        // Pestanyes no triades
    public static readonly Color Dark = new Color(0.08f, 0.09f, 0.11f, 1f);           // Text i signes a sobre del groc

    // Colors de realç. El groc és el principal: títols, botó triat, progrés, indicadors dels NPCs i fletxa de l'objectiu
    public static readonly Color Gold = new Color(1f, 0.84f, 0.29f, 1f);
    public static readonly Color Green = new Color(0.42f, 0.86f, 0.46f, 1f);
    public static readonly Color Red = new Color(0.96f, 0.36f, 0.3f, 1f);
    public static readonly Color RedLight = new Color(1f, 0.6f, 0.55f, 1f);           // Més clar, perquè es llegeixi bé a sobre dels panells foscos
    public static readonly Color Blue = new Color(0.55f, 0.75f, 1f, 1f);

    // Espai entre les lletres dels títols en majúscules («MISSIONS», «PAUSA»...)
    public const float TitleSpacing = 8f;

    // --- Rectangle arrodonit ---
    // Una textura de 64x64 amb cantonades de 20 píxels que es divideix en 9 trossos, perquè les cantonades no es deformin.
    // Amb Image.pixelsPerUnitMultiplier = RoundedCornerPixels / radi, les cantonades fan el radi que es vulgui
    public const float RoundedCornerPixels = 20f;
    public const float RoundedBorderPixels = 22f;

    private static Sprite roundedSprite;
    private static Sprite circleSprite;

    public static Texture2D CreateRoundedTexture()
    {
        return CreateTexture(64, (x, y) =>
        {
            // Distància amb signe a un rectangle de 64x64 amb cantonades de radi 20
            Vector2 q = new Vector2(Mathf.Abs(x - 32f) - 12f, Mathf.Abs(y - 32f) - 12f);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - 20f;
        });
    }

    // El rectangle arrodonit creat en temps de joc (el Quest Tracker no té cap imatge a l'escena).
    // Els menús en fan servir una còpia desada al projecte (Assets/UI/Arrodonit.png), que fa el constructor de menús
    public static Sprite RoundedSprite()
    {
        if (roundedSprite == null) roundedSprite = CreateSprite(CreateRoundedTexture(), RoundedBorderPixels);
        return roundedSprite;
    }

    // Cercle ple (les icones del Quest Tracker, dels avisos i del quadre de diàleg)
    public static Sprite CircleSprite()
    {
        if (circleSprite == null) circleSprite = CreateSprite(CreateTexture(64, (x, y) => Vector2.Distance(new Vector2(x, y), new Vector2(32f, 32f)) - 30.5f), 0f);
        return circleSprite;
    }

    // --- Peces per construir la interfície des del codi (Quest Tracker i quadre de diàleg) ---

    public static RectTransform NewRect(string objectName, Transform parent)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform));
        go.layer = 5; // UI
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        return rect;
    }

    // Col·loca un element des de la cantonada de dalt a l'esquerra del seu pare
    public static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    public static Image NewImage(string objectName, Transform parent, Sprite sprite, Color color)
    {
        RectTransform rect = NewRect(objectName, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    // Rectangle amb les cantonades arrodonides, el mateix dels menús (la imatge es divideix en 9 trossos i les cantonades no es deformen)
    public static void SetRounded(Image image, Color color, float radius)
    {
        image.sprite = RoundedSprite();
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = RoundedCornerPixels / radius;
        image.color = color;
        image.raycastTarget = false;
    }

    public static TextMeshProUGUI NewText(string objectName, Transform parent, float size, FontStyles style, Color color, TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft)
    {
        RectTransform rect = NewRect(objectName, parent);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.fontStyle = style;
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.richText = true;
        return text;
    }

    // Cada píxel és opac a dins de la forma (distància negativa) i es fon a la vora, en un píxel (vores suaus)
    public static Texture2D CreateTexture(int size, Func<float, float, float> distance)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = distance(x + 0.5f, y + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(0.5f - d) * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    public static Sprite CreateSprite(Texture2D texture, float border)
    {
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f, 0,
                             SpriteMeshType.FullRect, new Vector4(border, border, border, border));
    }
}
