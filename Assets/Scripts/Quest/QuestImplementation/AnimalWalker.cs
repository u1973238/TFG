using System.Collections;
using UnityEngine;

// Fa caminar un animal a saltets, per terra i per sobre dels ponts de teranyina. El fan servir els rescats
// (PlatformLinkTrigger i RescueRoute): cada mètode és una corrutina que el component que el crea executa en ordre
public class AnimalWalker
{
    private readonly Transform animal;
    private readonly float walkSpeed;
    private readonly float hopHeight;
    private readonly float stepLength; // Distància que avança a cada saltet
    private readonly float facingOffset; // Si l'animal camina de costat o d'esquena, gira aquest angle (graus) per corregir-ho
    private readonly float stopNearNPCDistance; // Si passa a prop d'un NPC s'hi atura al costat i el mira (0 = no)

    private NPCAnimator npcAnimator;
    private Quaternion baseRotation;
    private float feet; // Altura dels peus sobre el terra (el pivot del model pot no ser a terra)

    public Transform Friend { get; private set; } // L'NPC al costat del qual s'ha aturat, si n'hi ha

    public AnimalWalker(Transform animal, float walkSpeed, float hopHeight, float stepLength, float facingOffset, float stopNearNPCDistance)
    {
        this.animal = animal;
        this.walkSpeed = walkSpeed;
        this.hopHeight = hopHeight;
        this.stepLength = stepLength;
        this.facingOffset = facingOffset;
        this.stopNearNPCDistance = stopNearNPCDistance;
    }

    // Abans de caminar: si l'animal és un NPC, mentre camina el gir i el balanceig els fa aquest script
    public void Begin()
    {
        npcAnimator = animal.GetComponent<NPCAnimator>();
        if (npcAnimator != null) npcAnimator.enabled = false;
        baseRotation = animal.rotation;
        feet = HeightAboveGround();
    }

    // En arribar: es gira cap a l'NPC on s'ha aturat, fa una nuvolada i un saltet d'alegria, i torna a la seva animació
    public IEnumerator Celebrate()
    {
        if (Friend != null) yield return TurnTowards(Friend.position, 0.4f);

        Effects.Puff(animal.position, Vector3.up, new Color(1f, 0.85f, 0.3f, 0.9f), 12, 0.3f, 2f);
        AudioManager.Play("collect");
        yield return Hop(0.4f, hopHeight * 2f);

        if (npcAnimator != null)
        {
            npcAnimator.RecaptureBase();
            npcAnimator.enabled = true;
        }
    }

    public IEnumerator Hop(float duration, float height)
    {
        Vector3 start = animal.position;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            animal.position = start + Vector3.up * Mathf.Sin(Mathf.Clamp01(elapsed / duration) * Mathf.PI) * height;
            yield return null;
        }
        animal.position = start;
    }

    // Camina per terra fins a un punt, seguint el relleu. Si el punt és l'extrem d'un pont (que pot ser a la paret
    // d'un precipici), els últims metres baixa o puja suaument fins a l'altura del pont.
    // Si «stopNearNPC», s'atura abans si arriba al costat d'un NPC (perquè no se li posi a sobre)
    public IEnumerator WalkTo(Vector3 target, bool reachTargetHeight, bool stopNearNPC)
    {
        const float blend = 1.5f;
        Vector3 start = animal.position;
        Vector3 flatPath = Flat(target - start);
        float length = flatPath.magnitude;
        if (length < 0.05f) yield break;

        MissionNPC[] npcs = stopNearNPC && stopNearNPCDistance > 0f ? Object.FindObjectsByType<MissionNPC>() : new MissionNPC[0];

        float traveled = 0f;
        float lastGround = start.y - feet;
        while (traveled < length)
        {
            float before = traveled;
            traveled = Mathf.Min(length, traveled + walkSpeed * Time.deltaTime);
            float t = traveled / length;
            Vector3 point = start + flatPath * t;

            foreach (MissionNPC npc in npcs)
            {
                if (npc.transform.IsChildOf(animal) || animal.IsChildOf(npc.transform)) continue;
                if (FlatDistance(point, npc.transform.position) < stopNearNPCDistance)
                {
                    Friend = npc.transform;
                    yield break;
                }
            }

            // Altura: la del terra (el més proper a on ja era); al principi continua des d'on era, i al final arriba a l'altura del pont
            if (GroundHeight(point, lastGround, out float ground)) lastGround = ground;
            float height = lastGround + feet;
            height = Mathf.Lerp(height, start.y, 1f - Mathf.Clamp01(traveled / blend));
            if (reachTargetHeight) height = Mathf.Lerp(height, target.y + feet, 1f - Mathf.Clamp01((length - traveled) / blend));

            point.y = height;
            Step(point, before, traveled, flatPath, null);
            yield return null;
        }
    }

    // Camina per sobre del pont, de «entry» a «exit», seguint la corba dels fils i fent-los tremolar a cada pas
    public IEnumerator Cross(WebBridge path, bool fromStart, Vector3 entry, Vector3 exit)
    {
        float length = Vector3.Distance(entry, exit);
        float traveled = 0f;
        while (traveled < length)
        {
            float before = traveled;
            traveled = Mathf.Min(length, traveled + walkSpeed * Time.deltaTime);
            float t = traveled / length;

            // Si el pont desaparegués mentre el creua, continua en línia recta
            Vector3 point = path != null ? path.PointAt(fromStart ? t : 1f - t) : Vector3.Lerp(entry, exit, t);
            point.y += feet;
            Step(point, before, traveled, exit - entry, path);
            yield return null;
        }
    }

    // En acabar de caminar, posa els peus a terra (no es queda aturat a mig saltet)
    public IEnumerator Land()
    {
        if (!GroundHeight(animal.position, animal.position.y - feet - hopHeight, out float ground)) yield break;

        Vector3 from = animal.position;
        Vector3 to = new Vector3(from.x, ground + feet, from.z);
        float elapsed = 0f;
        while (elapsed < 0.12f)
        {
            elapsed += Time.deltaTime;
            animal.position = Vector3.Lerp(from, to, elapsed / 0.12f);
            yield return null;
        }
        animal.position = to;
    }

    public IEnumerator TurnTowards(Vector3 target, float duration)
    {
        Vector3 direction = Flat(target - animal.position);
        Vector3 baseForward = Flat(Quaternion.Euler(0f, facingOffset, 0f) * (baseRotation * Vector3.forward));
        if (direction.sqrMagnitude < 0.0001f || baseForward.sqrMagnitude < 0.0001f) yield break;

        Quaternion from = animal.rotation;
        Quaternion to = Quaternion.AngleAxis(Vector3.SignedAngle(baseForward, direction, Vector3.up), Vector3.up) * baseRotation;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            animal.rotation = Quaternion.Slerp(from, to, Mathf.SmoothStep(0f, 1f, elapsed / duration));
            yield return null;
        }
    }

    // Col·loca l'animal en un punt del camí amb l'animació de caminar: saltets, balanceig de costat a costat i girat cap on va
    private void Step(Vector3 point, float before, float traveled, Vector3 direction, WebBridge onBridge)
    {
        float phase = traveled / stepLength * Mathf.PI;

        // Cada vegada que toca a terra (o als fils): so de passa i, si és al pont, el fa tremolar
        if (Mathf.FloorToInt(traveled / stepLength) != Mathf.FloorToInt(before / stepLength))
        {
            AudioManager.Play("step", 0.3f, 0.1f);
            if (onBridge != null) onBridge.Wobble(0.12f);
        }

        animal.position = point + Vector3.up * Mathf.Abs(Mathf.Sin(phase)) * hopHeight;

        Vector3 flatDirection = Flat(direction);
        if (flatDirection.sqrMagnitude < 0.0001f) return;
        flatDirection.Normalize();

        Vector3 baseForward = Flat(Quaternion.Euler(0f, facingOffset, 0f) * (baseRotation * Vector3.forward));
        float yaw = baseForward.sqrMagnitude > 0.0001f ? Vector3.SignedAngle(baseForward, flatDirection, Vector3.up) : 0f;
        Quaternion facing = Quaternion.AngleAxis(yaw, Vector3.up) * baseRotation;
        Quaternion waddle = Quaternion.AngleAxis(Mathf.Sin(phase) * 6f, flatDirection);
        animal.rotation = Quaternion.Slerp(animal.rotation, waddle * facing, Time.deltaTime * 10f);
    }

    // Busca el terra sota un punt: de totes les superfícies que hi ha a sota i a sobre, la més propera a l'altura on ja era
    // (així no puja de cop a la copa d'un arbre). S'ignoren les zones invisibles, el mateix animal i l'aranya
    private bool GroundHeight(Vector3 point, float expectedY, out float ground)
    {
        ground = 0f;
        float best = float.MaxValue;
        Vector3 origin = new Vector3(point.x, expectedY + 10f, point.z);
        foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, 25f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(animal) || hit.collider.CompareTag("Player")) continue;
            float difference = Mathf.Abs(hit.point.y - expectedY);
            if (difference >= best) continue;
            best = difference;
            ground = hit.point.y;
        }
        return best < float.MaxValue;
    }

    private float HeightAboveGround()
    {
        return GroundHeight(animal.position, animal.position.y, out float ground) ? Mathf.Clamp(animal.position.y - ground, 0f, 3f) : 0f;
    }

    public static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }

    public static float FlatDistance(Vector3 a, Vector3 b) => Flat(a - b).magnitude;
}
