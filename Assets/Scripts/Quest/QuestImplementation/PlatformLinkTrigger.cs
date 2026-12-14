using System.Collections;
using UnityEngine;

// Zona de rescat: un volum invisible al buit entre dues plataformes. Quan un pont de teranyina el travessa,
// l'animal atrapat queda connectat i suma +1 a la missió. Es poden posar tantes zones com animals atrapats
// (posa a la missió «Required Amount» = nombre de zones). Si hi ha un animal assignat, camina fins al pont,
// el creua per sobre dels fils i baixa a l'altra banda.
// Per a un rescat que demana unir diverses plataformes, una darrere l'altra, fes servir RescueRoute
public class PlatformLinkTrigger : MonoBehaviour
{
    [Header("Configuración de la Misión")]
    [SerializeField] private string missionID = "conectar_plataformas";

    [Header("Animal rescatat (opcional)")]
    [SerializeField] private Transform rescuedAnimal; // L'animal atrapat
    [SerializeField] private Transform safePoint; // On va després de creuar el pont (si es deixa buit, s'atura una mica més enllà del pont)
    [SerializeField] private float walkSpeed = 2.5f;
    [SerializeField] private float hopHeight = 0.3f;
    [SerializeField] private float stepLength = 0.6f; // Distància que avança a cada saltet
    [SerializeField] private float facingOffset = 0f; // Si l'animal camina de costat o d'esquena, gira aquest angle (graus) per corregir-ho
    [SerializeField] private float stopNearNPCDistance = 3f; // Després del pont, si passa a prop d'un NPC s'hi atura al costat i el mira (0 = no)

    private bool isConnected = false;
    private bool bridgeDetected = false;
    private WebBridge bridge; // El pont que l'ha rescatat: l'animal hi camina per sobre

    // Per a la fletxa de l'objectiu
    public string MissionID => missionID;
    public bool IsRescued => isConnected;
    public Transform RescuedAnimal => rescuedAnimal;

    void Update()
    {
        // Si ja hi ha un pont però la missió encara no estava activa, ho tornem a intentar fins que el gestor accepti el progrés
        if (bridgeDetected && !isConnected && MissionManager.Instance != null)
        {
            isConnected = MissionManager.Instance.ProgressMission(missionID, 1);
            if (isConnected) OnRescued();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // Deteció si es una trenyina
        if (other.gameObject.layer == LayerMask.NameToLayer("Climbing"))
        {
            bridgeDetected = true;
            if (bridge == null) bridge = other.GetComponentInParent<WebBridge>();
        }
    }

    private void OnRescued()
    {
        if (MissionManager.Instance != null) MissionManager.Instance.ShowNotification("Animal rescatat!", NotificationKind.Success);
        if (rescuedAnimal != null) StartCoroutine(RescueWalk());
    }

    // --- L'animal creua el pont ---

    private IEnumerator RescueWalk()
    {
        AnimalWalker walker = new AnimalWalker(rescuedAnimal, walkSpeed, hopHeight, stepLength, facingOffset, stopNearNPCDistance);
        walker.Begin();

        // Un saltet d'alegria abans de començar a caminar
        yield return walker.Hop(0.4f, hopHeight * 2f);

        if (bridge != null)
        {
            // Va fins a l'extrem del pont que té més a prop, el creua i baixa a l'altra banda
            bool fromStart = AnimalWalker.FlatDistance(rescuedAnimal.position, bridge.StartPoint) <= AnimalWalker.FlatDistance(rescuedAnimal.position, bridge.EndPoint);
            Vector3 entry = fromStart ? bridge.StartPoint : bridge.EndPoint;
            Vector3 exit = fromStart ? bridge.EndPoint : bridge.StartPoint;

            yield return walker.WalkTo(entry, true, false);
            yield return walker.Cross(bridge, fromStart, entry, exit);

            Vector3 beyond = AnimalWalker.Flat(exit - entry).normalized * 3f;
            Vector3 destination = safePoint != null ? safePoint.position : exit + beyond;
            yield return walker.WalkTo(destination, false, true);
            yield return walker.Land();
        }
        else if (safePoint != null)
        {
            yield return walker.WalkTo(safePoint.position, false, true);
            yield return walker.Land();
        }

        // Si s'ha aturat al costat d'un NPC (per exemple, el que demanava ajuda), es gira cap a ell i ho celebra
        yield return walker.Celebrate();
    }

    private void OnDrawGizmosSelected()
    {
        // A l'editor es veu cap on anirà l'animal
        if (rescuedAnimal == null || safePoint == null) return;
        Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.8f);
        Gizmos.DrawLine(rescuedAnimal.position, safePoint.position);
        Gizmos.DrawWireSphere(safePoint.position, 0.5f);
    }
}
