using System.Collections;
using UnityEngine;

// Ruta de rescat: l'animal atrapat és a la primera plataforma i ha d'arribar a l'última, on és a salvo. Cal unir cada
// plataforma amb la següent amb un pont de teranyina. Un pont compta si un extrem és a una plataforma i l'altre a la
// següent: un pont que se'n salta alguna no compta. La missió avança en proporció a les unions fetes i es completa
// amb l'última (si la missió demana tantes unitats com unions, cada pont en suma una). L'animal avança a mesura que
// es fan els ponts, en ordre: creua cada pont quan existeix i, en arribar a l'última plataforma, va fins al lloc segur
public class RescueRoute : MonoBehaviour
{
    [Header("Missió")]
    [SerializeField] private string missionID = "conectar_plataformas";

    [Header("Plataformes, en ordre: de la de l'animal fins a la segura")]
    [SerializeField] private Collider[] platforms;
    [Tooltip("Opcional: un punt a cada buit (el primer, entre les plataformes 0 i 1), per a la fletxa de l'objectiu")]
    [SerializeField] private Transform[] gapMarkers;
    [SerializeField] private float anchorRadius = 0.35f; // Distància màxima entre l'extrem d'un pont i la plataforma

    [Header("Animal")]
    [SerializeField] private Transform rescuedAnimal;
    [SerializeField] private Transform safePoint; // On va en arribar a l'última plataforma (si es deixa buit, s'atura una mica més enllà del pont)
    [SerializeField] private float walkSpeed = 2.5f;
    [SerializeField] private float hopHeight = 0.3f;
    [SerializeField] private float stepLength = 0.6f; // Distància que avança a cada saltet
    [SerializeField] private float facingOffset = 0f; // Si l'animal camina de costat o d'esquena, gira aquest angle (graus) per corregir-ho
    [SerializeField] private float stopNearNPCDistance = 3f; // Al final, si passa a prop d'un NPC s'hi atura al costat i el mira (0 = no)

    private const float CheckInterval = 0.25f;
    private readonly Collider[] overlap = new Collider[32];
    private bool[] linked; // Unions que tenen (o han tingut) un pont
    private int announced; // Unions ja anunciades al jugador
    private float nextCheck;
    private bool walking;
    private bool rescued;

    public string MissionID => missionID;
    public bool IsRescued => rescued;
    public Transform RescuedAnimal => rescuedAnimal;
    public int LinkCount => platforms != null && platforms.Length > 1 ? platforms.Length - 1 : 0;
    public int AnimalPlatform { get; private set; } // La plataforma on és l'animal (0 = la de l'inici)

    // Unions fetes que compten: només quan la missió ja s'ha acceptat
    public int ConnectedCount => Started ? Count(linked) : 0;

    // Per a la fletxa de l'objectiu: el primer buit que encara no té pont (null si no n'hi ha cap o no té punt)
    public Transform NextGap
    {
        get
        {
            for (int i = 0; i < LinkCount; i++)
            {
                if (linked != null && linked[i]) continue;
                return gapMarkers != null && i < gapMarkers.Length ? gapMarkers[i] : null;
            }
            return null;
        }
    }

    private MissionData Mission => MissionManager.Instance != null ? MissionManager.Instance.allMissions.Find(m => m != null && m.missionID == missionID) : null;

    // La missió s'ha acceptat (l'animal no es mou abans que el jugador hagi parlat amb qui demana ajuda)
    private bool Started
    {
        get
        {
            MissionData mission = Mission;
            return mission != null && (mission.isActive || mission.isCompleted);
        }
    }

    void Awake()
    {
        linked = new bool[LinkCount];
    }

    void Update()
    {
        if (rescued || LinkCount == 0 || Time.time < nextCheck) return;
        nextCheck = Time.time + CheckInterval;

        // Unions noves (també les dels ponts fets abans de parlar amb l'NPC: compten quan s'accepta la missió)
        WebBridge[] bridges = FindObjectsByType<WebBridge>();
        for (int i = 0; i < LinkCount; i++)
            if (!linked[i] && FindBridge(bridges, i, out _, out _)) linked[i] = true;

        MissionManager manager = MissionManager.Instance;
        MissionData mission = Mission;
        if (manager == null || mission == null || !(mission.isActive || mission.isCompleted)) return;

        int done = Count(linked);
        if (done > announced)
        {
            if (done < LinkCount) manager.ShowNotification($"Plataformes unides: {done} de {LinkCount}", NotificationKind.Info);
            announced = done;
        }

        // Progrés proporcional: amb l'última unió s'arriba a la quantitat que demana la missió
        if (!mission.isCompleted)
        {
            int target = mission.requiredAmount * done / LinkCount;
            if (target > mission.currentAmount) manager.ProgressMission(missionID, target - mission.currentAmount);
        }

        if (!walking && done > 0 && rescuedAnimal != null) StartCoroutine(Walk());
    }

    private static int Count(bool[] values)
    {
        int count = 0;
        if (values != null) foreach (bool value in values) if (value) count++;
        return count;
    }

    // --- L'animal avança pont a pont ---

    private IEnumerator Walk()
    {
        walking = true;
        AnimalWalker walker = new AnimalWalker(rescuedAnimal, walkSpeed, hopHeight, stepLength, facingOffset, stopNearNPCDistance);
        walker.Begin();

        // Un saltet d'alegria abans de començar a caminar
        yield return walker.Hop(0.4f, hopHeight * 2f);

        Vector3 lastEntry = rescuedAnimal.position;
        Vector3 lastExit = rescuedAnimal.position;
        for (int link = 0; link < LinkCount; link++)
        {
            // Espera que aquesta unió tingui pont: potser el jugador encara l'ha de fer
            WebBridge bridge = null;
            bool fromStart = true;
            while (!linked[link] || !FindBridge(FindObjectsByType<WebBridge>(), link, out bridge, out fromStart))
                yield return new WaitForSeconds(CheckInterval);

            lastEntry = fromStart ? bridge.StartPoint : bridge.EndPoint;
            lastExit = fromStart ? bridge.EndPoint : bridge.StartPoint;
            yield return walker.WalkTo(lastEntry, true, false);
            yield return walker.Cross(bridge, fromStart, lastEntry, lastExit);
            AnimalPlatform = link + 1;
        }

        // Ja és a l'última plataforma: va fins al lloc segur (o una mica més enllà del pont)
        Vector3 destination = safePoint != null ? safePoint.position : lastExit + AnimalWalker.Flat(lastExit - lastEntry).normalized * 3f;
        yield return walker.WalkTo(destination, false, true);
        yield return walker.Land();

        rescued = true;
        if (MissionManager.Instance != null) MissionManager.Instance.ShowNotification("Animal rescatat!", NotificationKind.Success);
        yield return walker.Celebrate();
    }

    // --- Quins ponts uneixen les plataformes ---

    // Busca un pont que uneixi la plataforma «link» amb la següent. «fromStart» diu si el pont comença a la primera
    private bool FindBridge(WebBridge[] bridges, int link, out WebBridge found, out bool fromStart)
    {
        found = null;
        fromStart = true;
        Collider from = platforms[link], to = platforms[link + 1];
        if (from == null || to == null) return false;

        foreach (WebBridge bridge in bridges)
        {
            if (bridge == null) continue;
            if (Touches(bridge.StartPoint, from) && Touches(bridge.EndPoint, to))
            {
                found = bridge;
                fromStart = true;
                return true;
            }
            if (Touches(bridge.EndPoint, from) && Touches(bridge.StartPoint, to))
            {
                found = bridge;
                fromStart = false;
                return true;
            }
        }
        return false;
    }

    // L'extrem d'un pont és on el fil s'ha enganxat: si la plataforma hi és a tocar, el pont hi està lligat
    private bool Touches(Vector3 point, Collider platform)
    {
        int count = Physics.OverlapSphereNonAlloc(point, anchorRadius, overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (overlap[i] == platform) return true;
        return false;
    }

    private void OnDrawGizmosSelected()
    {
        // A l'editor es veu el camí: l'animal, els buits que cal unir i el lloc segur
        Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.8f);
        Vector3? previous = rescuedAnimal != null ? rescuedAnimal.position : (Vector3?)null;
        if (gapMarkers != null)
        {
            foreach (Transform gap in gapMarkers)
            {
                if (gap == null) continue;
                Gizmos.DrawWireSphere(gap.position, 0.6f);
                if (previous.HasValue) Gizmos.DrawLine(previous.Value, gap.position);
                previous = gap.position;
            }
        }
        if (safePoint == null) return;
        Gizmos.DrawWireSphere(safePoint.position, 0.5f);
        if (previous.HasValue) Gizmos.DrawLine(previous.Value, safePoint.position);
    }
}
