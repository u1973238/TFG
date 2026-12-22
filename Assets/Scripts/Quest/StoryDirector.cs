using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// La història: en començar la partida, la marieta guia crida l'aranya, li explica què ha passat a l'illa i li demana ajuda;
// quan s'han lliurat totes les missions, li dona les gràcies abans de la pantalla de victòria. Mentre parla, la càmera l'ensenya.
// Els textos i els noms són a StoryData (Assets/Resources/Historia). Es crea sol en carregar una escena amb missions, com el Quest Tracker
public class StoryDirector : MonoBehaviour
{
    private const string StoryResource = "Historia";
    private const float IntroDelay = 1.2f;    // Segons després de prémer Jugar (l'aranya aterra i la càmera es col·loca)
    private const float ViewDistance = 5f;    // Distància de la càmera a la marieta mentre parla
    private const float TwoShotDistance = 8f; // Si l'aranya és més a prop que això, la càmera les ensenya totes dues

    private static StoryDirector instance;
    private static bool hooked;

    private StoryData story;
    private float introTime = -1f;

    // Per a les proves
    public static StoryData Story => instance != null ? instance.story : null;
    public static bool IntroFinished { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        CreateIfNeeded();
        if (hooked) return;
        hooked = true;

        // Quan es torna a carregar el nivell (per exemple, en tornar al menú principal), es crea de nou
        SceneManager.sceneLoaded += (scene, mode) => CreateIfNeeded();
    }

    private static void CreateIfNeeded()
    {
        if (FindAnyObjectByType<MissionManager>() == null || FindAnyObjectByType<StoryDirector>() != null) return;
        new GameObject("Historia").AddComponent<StoryDirector>();
    }

    void Awake()
    {
        instance = this;
        IntroFinished = false;

        // Si encara no s'ha creat la història, es fan servir els textos per defecte (sense noms per a cada marieta)
        story = Resources.Load<StoryData>(StoryResource);
        if (story == null) story = ScriptableObject.CreateInstance<StoryData>();

        MainMenu.GameStarted += OnGameStarted;
    }

    void OnDestroy()
    {
        MainMenu.GameStarted -= OnGameStarted;
        if (instance == this) instance = null;
    }

    private void OnGameStarted()
    {
        if (story.playIntro && story.introLines.Count > 0)
        {
            introTime = Time.time + IntroDelay;
            WatchSpider(FindGuide()); // Ja es gira ara, perquè estigui de cara quan hi arribi la càmera
        }
        else IntroFinished = true;
    }

    void Update()
    {
        if (introTime < 0f || Time.time < introTime) return;
        introTime = -1f;

        Talk(story.introLines, () =>
        {
            IntroFinished = true;
            if (MissionManager.Instance != null && !string.IsNullOrEmpty(story.introHint))
            {
                MissionManager.Instance.ShowNotification(story.introHint, NotificationKind.Info);
            }
        });
    }

    // El nom de la marieta que dona una missió (el que surt al quadre de diàleg)
    public static string NameFor(MissionData mission)
    {
        StoryData data = instance != null ? instance.story : null;
        return data != null ? data.NameFor(mission) : "Marieta";
    }

    // El final de la història. Torna fals si no n'hi ha (llavors la pantalla de victòria surt de seguida)
    public static bool PlayEnding(Action done)
    {
        if (instance == null || instance.story.endingLines.Count == 0) return false;
        instance.Talk(instance.story.endingLines, done);
        return true;
    }

    // La marieta guia parla: la càmera l'ensenya mentre dura la conversa i, en acabar, torna a l'aranya
    private void Talk(List<string> lines, Action done)
    {
        MissionNPC guide = FindGuide();
        string speaker = guide != null ? story.NameFor(guide.missionToGive) : story.defaultName;
        WatchSpider(guide);

        ThirdPersonCamera followCamera = FindAnyObjectByType<ThirdPersonCamera>();
        GameObject spider = GameObject.FindGameObjectWithTag("Player");
        bool framing = guide != null && followCamera != null && spider != null;
        if (framing) Frame(followCamera, guide.transform, spider.transform);

        Action finished = () =>
        {
            if (framing) followCamera.ReleasePoint();
            done?.Invoke();
        };
        if (!DialogueUI.Show(speaker, lines, guide != null ? guide.transform : null, null, finished)) finished();
    }

    // La guia és la marieta que dona la missió triada a la història; si no n'hi ha cap, la més propera a l'aranya
    private MissionNPC FindGuide()
    {
        MissionNPC[] npcs = FindObjectsByType<MissionNPC>();
        if (story.guideMission != null)
        {
            foreach (MissionNPC npc in npcs)
            {
                if (npc.missionToGive == story.guideMission) return npc;
            }
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        MissionNPC nearest = null;
        float best = float.MaxValue;
        foreach (MissionNPC npc in npcs)
        {
            float distance = player != null ? (npc.transform.position - player.transform.position).sqrMagnitude : 0f;
            if (distance < best)
            {
                best = distance;
                nearest = npc;
            }
        }
        return nearest;
    }

    // La guia mira l'aranya encara que sigui lluny (les altres marietes només es giren quan s'hi acosta). La càmera es posa
    // al costat de l'aranya, o sigui que així parla de cara i no d'esquena
    private static void WatchSpider(MissionNPC guide)
    {
        NPCAnimator animator = guide != null ? guide.GetComponent<NPCAnimator>() : null;
        if (animator != null) animator.lookDistance = float.PositiveInfinity;
    }

    // On es posa la càmera mentre la marieta parla. Si l'aranya és lluny (en començar), només la marieta, mirada des del costat de l'aranya.
    // Si és a prop, totes dues de costat: des de darrere de l'aranya, l'aranya (que és més gran) la taparia
    private static void Frame(ThirdPersonCamera followCamera, Transform guide, Transform spider)
    {
        Vector3 head = HeadPoint(guide);
        Vector3 toSpider = spider.position - head;
        toSpider.y = 0f;
        float separation = toSpider.magnitude;

        if (separation > TwoShotDistance || separation < 0.01f)
        {
            Vector3 towardSpider = separation > 0.01f ? toSpider / separation : -followCamera.transform.forward;
            followCamera.HoldView(head, towardSpider + Vector3.up * 0.5f, ViewDistance);
            return;
        }

        // El punt entre totes dues, mirat de través pel costat on ja era la càmera (així no fa un tomb) i una mica des del costat
        // de la marieta: ella, que és petita, queda al davant i l'aranya, al darrere
        Vector3 towardGuide = -toSpider / separation;
        Vector3 middle = Vector3.Lerp(head, spider.position, 0.45f);
        Vector3 side = Vector3.Cross(Vector3.up, towardGuide);
        if (Vector3.Dot(side, followCamera.transform.position - middle) < 0f) side = -side;
        followCamera.HoldView(middle, side + towardGuide * 0.6f + Vector3.up * 0.45f, Mathf.Max(ViewDistance, separation * 1.3f + 3.5f));
    }

    // El mig del model de la marieta (on mira la càmera)
    private static Vector3 HeadPoint(Transform npc)
    {
        Renderer[] renderers = npc.GetComponentsInChildren<Renderer>();
        Bounds bounds = new Bounds(npc.position, Vector3.zero);
        bool found = false;
        foreach (Renderer renderer in renderers)
        {
            // Només el model (no els textos flotants ni l'indicador «!» de sobre del cap)
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
            if (renderer.GetComponent<TMPro.TMP_Text>() != null) continue;
            if (!found) bounds = renderer.bounds;
            else bounds.Encapsulate(renderer.bounds);
            found = true;
        }
        return found ? bounds.center : npc.position + Vector3.up * 0.5f;
    }
}
