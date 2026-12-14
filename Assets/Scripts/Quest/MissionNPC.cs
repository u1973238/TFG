using System.Collections.Generic;
using TMPro;
using UnityEngine;

// Marieta que dona una missió. En prémer E a prop, parla al quadre de diàleg (DialogueUI) amb el seu nom (StoryData)
// i, quan s'acaba la conversa, activa la missió o la lliura. Cada línia d'un diàleg és una pantalla del quadre
public class MissionNPC : MonoBehaviour
{
    [Header("Referències d'Arquitectura")]
    [SerializeField] private InputReader inputReader;
    public MissionData missionToGive;

    [Header("Interfície Flotant (NOU)")]
    [SerializeField] private GameObject visualPrompt;
    [SerializeField] private TextMeshProUGUI liveDialog;

    [Header("Diàlegs (cada línia és una pantalla del quadre de diàleg)")]
    public string interactionPrompt = "Prem E per parlar";
    [TextArea(2, 4)] public string dialegInicial = "Hola, aranya! Em pots ajudar a recollir aquests objectes?";
    [TextArea(2, 4)] public string dialegEnProgres = "Encara estàs treballant en el meu encàrrec?";
    [TextArea(2, 4)] public string dialegCompletat = "Uau, moltes gràcies per salvar-me!"; // Es diu en lliurar la missió
    [TextArea(2, 4)] public string dialegDespres = "Gràcies una altra vegada per la teva ajuda!"; // Quan ja està lliurada
    [TextArea(2, 4)] public string dialegBloquejat = "Encara no estàs preparada per a això. Primer ajuda altres animals de l'illa."; // Si falta alguna missió prèvia

    // Quan s'acaba una conversa amb aquesta marieta (la cursa, per exemple, comença llavors)
    public event System.Action ConversationFinished;

    private bool playerInRange = false;

    void Start()
    {
        inputReader.interactEvent += HandleInteraction;

        // L'animació s'afegeix sola si el prefab encara no la té
        if (GetComponent<NPCAnimator>() == null) gameObject.AddComponent<NPCAnimator>();

        if (visualPrompt != null)
        {
            visualPrompt.SetActive(false);
        }
    }

    void OnDestroy()
    {
        inputReader.interactEvent -= HandleInteraction;
    }

    void Update()
    {
        // El cartell «Prem E per parlar» només es veu quan l'aranya és a prop i ningú no parla
        if (visualPrompt == null) return;
        bool show = playerInRange && !DialogueUI.IsOpen;
        if (visualPrompt.activeSelf != show) visualPrompt.SetActive(show);
    }

    private void HandleInteraction()
    {
        if (!playerInRange || DialogueUI.IsOpen || missionToGive == null) return;

        if (!missionToGive.isActive && !missionToGive.isCompleted)
        {
            // Si cal acabar abans altres missions, la marieta diu quines
            List<MissionData> missing = MissionManager.Instance.GetMissingRequirements(missionToGive);
            if (missing.Count > 0)
            {
                List<string> lines = DialogueUI.SplitPages(dialegBloquejat);
                if (lines.Count == 0) lines.Add("");
                List<string> titles = missing.ConvertAll(m => m.title);
                lines[lines.Count - 1] += "\n<size=80%><i>Abans: " + string.Join(", ", titles) + "</i></size>";
                Talk(lines, null);
                return;
            }

            // La missió s'activa quan s'acaba de llegir què demana
            Talk(DialogueUI.SplitPages(dialegInicial), () => MissionManager.Instance.ActivateMission(missionToGive.missionID));
        }
        else if (missionToGive.isActive && !missionToGive.isCompleted)
        {
            Talk(DialogueUI.SplitPages(dialegEnProgres), null);
        }
        else if (missionToGive.IsReadyToDeliver)
        {
            // Lliurament: en acabar de parlar, la missió s'acaba i l'aranya rep la recompensa (surt a l'avís de dalt)
            Talk(DialogueUI.SplitPages(dialegCompletat), () => MissionManager.Instance.DeliverMission(missionToGive));
        }
        else
        {
            Talk(DialogueUI.SplitPages(dialegDespres), null);
        }
    }

    // Obre el quadre de diàleg amb el nom d'aquesta marieta
    private void Talk(List<string> lines, System.Action then)
    {
        System.Action finished = () =>
        {
            then?.Invoke();
            ConversationFinished?.Invoke();
        };

        if (!DialogueUI.Show(StoryDirector.NameFor(missionToGive), lines, transform, inputReader, finished)) finished();
    }

    private void OnTriggerEnter(Collider other)
    {
        // El cartell «Prem E per parlar» surt quan l'aranya s'apropa (Update)
        if (other.CompareTag("Player"))
        {
            playerInRange = true;
            if (liveDialog != null) liveDialog.text = interactionPrompt;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player")) playerInRange = false;
    }
}
