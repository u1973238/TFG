using UnityEngine;

// Animació de les potes de l'aranya, feta per codi. El model (Aranya.fbx) té un esquelet amb fèmur, tíbia i peu a cada pota,
// i aquí es decideix a cada fotograma on va cada peu. Així les potes s'adapten a qualsevol superfície, cosa que un clip fix no podria fer:
//  - Cada peu es recolza en un punt (terra, paret, sostre, tronc o pont) i s'hi queda quiet mentre el cos avança. Quan li toca, fa un pas.
//  - Les potes van en dos grups de quatre que s'alternen, com les aranyes de debò: mentre un fa el pas, l'altre aguanta el cos.
//  - Els girs del fèmur i de la tíbia es calculen a partir del punt on ha d'anar el peu (cinemàtica inversa, vegeu BendLeg).
//  - A l'aire, les potes s'encongeixen o s'obren, i les dues del davant agafen el fil mentre es balanceja.
// Només mou els ossos del model: no toca ni el Rigidbody ni el col·lisionador
[DefaultExecutionOrder(50)] // Després de SpiderBodyAnimator, que mou i escala tot el model
public class SpiderLegAnimator : MonoBehaviour
{
    [Header("Passes")]
    [Tooltip("Metres que avança l'aranya en un cicle sencer (un pas de cada grup de potes) quan va a poc a poc")]
    public float slowStride = 1f;
    [Tooltip("El mateix, quan va a la velocitat de 'fastSpeed': com més corre, més llargues són les passes")]
    public float fastStride = 2f;
    public float fastSpeed = 9f;
    public float stepHeight = 0.35f; // Alçada a què s'aixeca el peu en fer un pas (metres)
    public float minStepTime = 0.07f; // Segons que dura un pas, com a mínim (corrent) i com a màxim (a poc a poc)
    public float maxStepTime = 0.16f;
    [Tooltip("Amb l'aranya quieta, un peu que hagi quedat més lluny que això del seu lloc de repòs s'hi torna a posar")]
    public float restTolerance = 0.25f;
    [Tooltip("Graus que s'obren en ventall les potes del davant i del darrere, perquè no es creuin en córrer (0 = com al model)")]
    public float legSpread = 18f;

    [Header("On es posen els peus")]
    public LayerMask footLayers = 1 | 1 << 3 | 1 << 6; // Default, Walkable i Climbing
    public float reachUp = 0.45f; // Des d'on es busca la superfície, per sobre i per sota d'on descansaria el peu
    public float reachDown = 0.9f;

    [Header("Cos")]
    public float maxGroundTilt = 35f; // Graus que s'inclina el cos per seguir el pendent quan camina
    public float maxHangTilt = 50f; // Graus que s'inclina per penjar del fil, com un pèndol
    public float tiltSpeed = 10f;

    [Header("A l'aire")]
    public float pushTime = 0.12f; // En saltar, els peus es queden aquest temps a terra i les potes s'estiren: és l'impuls
    public float poseSpeed = 14f; // Rapidesa amb què les potes canvien de postura

    [Header("Repòs")]
    public float fidgetInterval = 3f; // Cada quants segons, més o menys, belluga una pota quan està quieta (0 = mai)

    private enum FootState { Planted, Stepping, Free }

    // Un punt on es recolza un peu. Si el que hi ha a sota es mou (una roca, un pont que tremola), el punt també s'hi mou
    private struct Foothold
    {
        public Vector3 point;
        public Transform support;
        public Vector3 supportPoint;
        public WebBridge bridge;
        public float along, side;

        public Vector3 Position
        {
            get
            {
                if (bridge != null) return PointOnBridge(bridge, along, side);
                return support != null ? support.TransformPoint(supportPoint) : point;
            }
        }
    }

    private class Leg
    {
        public int pair; // 0 = les del davant, 3 = les del darrere
        public float side; // -1 = esquerra, 1 = dreta
        public float phase; // En quin moment del cicle fa el pas (els dos grups, separats mig cicle)
        public Vector3 home; // On descansa el peu respecte al centre de l'aranya (metres)
        public float reach; // Fins on arriba la pota (metres)

        // Ossos i mesures, en l'espai de l'os del cos
        public Transform femur, tibia;
        public Vector3 hip;
        public Vector3 pole; // Cap on es doblega el genoll: amunt i una mica cap enfora
        public float femurLength, tibiaLength;
        public Quaternion femurRest, tibiaRest;

        // Estat
        public FootState state = FootState.Free;
        public Vector3 foot; // On és el peu ara mateix (món)
        public Vector3 local; // El mateix respecte al cos, mentre el peu no toca res
        public Foothold hold;
        public Vector3 from;
        public Vector3 wander; // Petit desplaçament quan belluga una pota estant quieta
        public float progress, duration, height;
        public bool steppedThisTurn;
    }

    private readonly Leg[] legs = new Leg[8];
    private Transform body, head, abdomen;
    private Vector3 bodyRestPosition, bodyPivot;
    private Quaternion bodyRestRotation, headRest, abdomenRest;

    private SpiderLocomotion locomotion;
    private SpiderClimbing climbing;
    private SpiderSwingingSimple swinging;
    private float bodyRadius = 1f;

    // Moviment de l'aranya, mesurat a partir de la posició (amb MovePosition, la velocitat del Rigidbody no inclou el caminar)
    private Vector3 lastPosition;
    private Quaternion lastRotation;
    private Vector3 velocity;
    private Vector3 angularVelocity; // Radians per segon

    private Quaternion tilt = Quaternion.identity; // Inclinació del model respecte al Rigidbody
    private Quaternion bodyRotation = Quaternion.identity;
    private Vector3 bodyUp = Vector3.up;
    private bool onSurface, walking, hanging;
    private WebBridge bridge; // El pont on és l'aranya, si n'hi ha
    private float airTime;
    private float landing; // A l'aire: 1 = a punt de tocar terra

    private float gait; // Moment del cicle de les passes (0..1)
    private float walkWeight; // 0 = quieta, 1 = caminant
    private float stepTime, standTime; // Segons que dura cada pas i que el peu es queda quiet entre un pas i l'altre
    private float nextFidget;
    private int restCheck;

    private float threadLength;
    private float reeled; // Metres de fil que ha recollit: les potes del davant s'hi enfilen

    private Vector2 headAngles, headSpeed, abdomenAngles, abdomenSpeed;

    // Moment del cicle de les passes, perquè el bot del cos (SpiderBodyAnimator) hi vagi al compàs
    public float GaitPhase => gait;

    void Start()
    {
        locomotion = GetComponent<SpiderLocomotion>();
        climbing = GetComponent<SpiderClimbing>();
        swinging = GetComponent<SpiderSwingingSimple>();
        Collider bodyCollider = GetComponent<Collider>();
        if (bodyCollider != null && bodyCollider.bounds.extents.y > 0f) bodyRadius = bodyCollider.bounds.extents.y;

        // Si el model no té esquelet, les potes es queden quietes i la resta continua funcionant
        if (climbing == null || climbing.CharacterMesh == null || !FindBones(climbing.CharacterMesh))
        {
            enabled = false;
            return;
        }

        // Amb les potes estirades, el model ocupa més que en repòs: si no, podria desaparèixer a la vora de la pantalla
        foreach (SkinnedMeshRenderer skin in climbing.CharacterMesh.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Bounds bounds = skin.localBounds;
            bounds.Expand(bounds.size * 0.6f);
            skin.localBounds = bounds;
        }

        nextFidget = fidgetInterval;
        ResetFeet();
    }

    // ---------- Esquelet ----------

    private bool FindBones(Transform model)
    {
        body = FindBone(model, "Cos");
        head = FindBone(model, "Cap");
        abdomen = FindBone(model, "Abdomen");
        if (body == null || head == null || abdomen == null) return false;

        bodyRestPosition = body.localPosition;
        bodyRestRotation = body.localRotation;
        headRest = head.localRotation;
        abdomenRest = abdomen.localRotation;
        bodyPivot = body.parent.InverseTransformPoint(transform.position);
        Vector3 up = body.InverseTransformDirection(transform.up);
        float scale = body.lossyScale.x;

        for (int i = 0; i < legs.Length; i++)
        {
            int pair = i / 2;
            bool right = i % 2 == 1;
            string boneName = (pair + 1) + (right ? ".R" : ".L");
            Leg leg = new Leg { pair = pair, side = right ? 1f : -1f };
            leg.femur = FindBone(model, "Femur" + boneName);
            leg.tibia = FindBone(model, "Tibia" + boneName);
            Transform footBone = FindBone(model, "Peu" + boneName);
            if (leg.femur == null || leg.tibia == null || footBone == null) return false;

            // Mesures de la pota en repòs
            leg.hip = leg.femur.localPosition;
            Vector3 knee = body.InverseTransformPoint(leg.tibia.position);
            Vector3 foot = body.InverseTransformPoint(footBone.position);
            leg.femurLength = Vector3.Distance(leg.hip, knee);
            leg.tibiaLength = Vector3.Distance(knee, foot);
            leg.reach = (leg.femurLength + leg.tibiaLength) * scale * 0.97f;

            // Els girs es guarden respecte a la direcció de l'os: després només cal saber cap on apunta
            Vector3 outward = Vector3.ProjectOnPlane(foot - leg.hip, up).normalized;
            Vector3 normal = BendNormal(foot - leg.hip, up + outward * 0.35f);
            leg.femurRest = Quaternion.Inverse(Quaternion.LookRotation(knee - leg.hip, normal)) * leg.femur.localRotation;
            leg.tibiaRest = Quaternion.Inverse(Quaternion.LookRotation(foot - knee, normal)) * leg.femur.localRotation * leg.tibia.localRotation;

            // On descansa el peu: com al model, però amb les potes una mica obertes en ventall
            Vector3 hip = transform.InverseTransformPoint(leg.femur.position);
            Vector3 rest = transform.InverseTransformPoint(footBone.position) - hip;
            rest.y = 0f;
            Quaternion fan = Quaternion.Euler(0f, -leg.side * Mathf.Lerp(legSpread, -legSpread, pair / 3f), 0f);
            leg.home = hip + fan * rest;
            leg.home.y = -bodyRadius;
            leg.pole = up + body.InverseTransformDirection(transform.TransformDirection(fan * rest)).normalized * 0.35f;

            // Dos grups: 1a esquerra, 2a dreta, 3a esquerra i 4a dreta; i les altres quatre. Dins del grup, les del davant van un pèl abans
            leg.phase = ((pair + (right ? 1 : 0)) % 2) * 0.5f - pair * 0.03f;
            legs[i] = leg;
        }
        return true;
    }

    private static Transform FindBone(Transform parent, string boneName)
    {
        if (parent.name == boneName) return parent;
        foreach (Transform child in parent)
        {
            Transform found = FindBone(child, boneName);
            if (found != null) return found;
        }
        return null;
    }

    // ---------- Cada fotograma ----------

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return; // Joc aturat

        MeasureMotion(dt);
        UpdateBody(dt);
        UpdateGait(dt);
        foreach (Leg leg in legs)
        {
            UpdateFoot(leg, dt);
            BendLeg(leg);
        }
        AnimateHeadAndAbdomen(Mathf.Min(dt, 0.05f));
    }

    private void MeasureMotion(float dt)
    {
        Vector3 position = transform.position;
        Vector3 move = position - lastPosition;
        Quaternion turn = transform.rotation * Quaternion.Inverse(lastRotation);
        lastPosition = position;
        lastRotation = transform.rotation;

        // Ha aparegut en un altre lloc (per exemple, després de caure a l'aigua): els peus hi van de cop
        if (move.sqrMagnitude > 16f)
        {
            ResetFeet();
            return;
        }

        velocity = Vector3.Lerp(velocity, move / dt, 1f - Mathf.Exp(-20f * dt));
        turn.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        angularVelocity = Vector3.Lerp(angularVelocity, axis * (angle * Mathf.Deg2Rad / dt), 1f - Mathf.Exp(-15f * dt));
    }

    private void ResetFeet()
    {
        lastPosition = transform.position;
        lastRotation = transform.rotation;
        velocity = angularVelocity = Vector3.zero;
        tilt = Quaternion.identity;
        foreach (Leg leg in legs)
        {
            leg.state = FootState.Free;
            leg.local = leg.home;
            leg.foot = transform.position + transform.rotation * leg.home;
        }
    }

    // Sobre què és l'aranya i com s'inclina el cos: segueix el pendent del terra i, penjada, la direcció del fil
    private void UpdateBody(float dt)
    {
        Vector3 up = transform.up;
        bool hasGround = Physics.Raycast(transform.position, -up, out RaycastHit belly, bodyRadius + 0.6f, footLayers, QueryTriggerInteraction.Ignore);
        onSurface = climbing.IsClimbing || (locomotion != null && locomotion.IsGrounded) || (hasGround && belly.distance < bodyRadius + 0.2f);
        bridge = null;
        if (onSurface && hasGround) belly.collider.TryGetComponent(out bridge);
        airTime = onSurface ? 0f : airTime + dt;

        UpdateThread(dt);

        Vector3 targetUp = up;
        if (onSurface)
        {
            // Escalant, el Rigidbody ja segueix la superfície; caminant, sempre va dret i cal inclinar el model
            if (!climbing.IsClimbing && hasGround) targetUp = Vector3.RotateTowards(up, belly.normal, maxGroundTilt * Mathf.Deg2Rad, 0f);
        }
        else if (hanging)
        {
            targetUp = Vector3.RotateTowards(up, (swinging.AttachPoint - transform.position).normalized, maxHangTilt * Mathf.Deg2Rad, 0f);
        }
        else
        {
            // En saltar aixeca una mica el cap i en caure el baixa
            targetUp = up - transform.forward * Mathf.Clamp(velocity.y * 0.03f, -0.25f, 0.25f);
        }

        Quaternion targetTilt = Quaternion.FromToRotation(Vector3.up, transform.InverseTransformDirection(targetUp));
        tilt = Quaternion.Slerp(tilt, targetTilt, 1f - Mathf.Exp(-tiltSpeed * dt));
        bodyRotation = transform.rotation * tilt;
        bodyUp = bodyRotation * Vector3.up;

        // L'os del cos gira al voltant del centre de l'aranya (el del col·lisionador), amb un petit balanceig a cada pas
        Quaternion sway = Quaternion.Euler(0f, 0f, Mathf.Sin(gait * 2f * Mathf.PI) * 1.5f * walkWeight);
        Quaternion toParent = Quaternion.Inverse(transform.rotation) * body.parent.rotation;
        Quaternion turn = Quaternion.Inverse(toParent) * (tilt * sway) * toParent;
        body.localRotation = turn * bodyRestRotation;
        body.localPosition = bodyPivot + turn * (bodyRestPosition - bodyPivot);

        // Quan és a punt d'aterrar, les potes baixen a buscar el terra
        landing = 0f;
        if (!onSurface && !hanging && velocity.y < -1f
            && Physics.Raycast(transform.position, Vector3.down, out RaycastHit below, bodyRadius - velocity.y * 0.3f, footLayers, QueryTriggerInteraction.Ignore))
        {
            landing = 1f - Mathf.Clamp01((below.distance - bodyRadius) / (-velocity.y * 0.3f));
        }
    }

    private void UpdateThread(float dt)
    {
        bool attached = swinging != null && swinging.IsWebAttached;
        if (attached)
        {
            // Si el fil s'escurça de pressa és que l'està recollint (balancejant-se, la llargada gairebé no canvia)
            float length = Vector3.Distance(swinging.AttachPoint, transform.position);
            float shortened = threadLength - length;
            if (hanging && shortened > 2f * dt) reeled += shortened;
            threadLength = length;
        }
        hanging = attached;
    }

    // El compàs de les passes: com més de pressa va (o gira), més ràpides i més llargues
    private void UpdateGait(float dt)
    {
        float speed = Vector3.ProjectOnPlane(velocity, bodyUp).magnitude + Mathf.Abs(Vector3.Dot(angularVelocity, bodyUp));
        walking = onSurface && speed > 0.4f;
        walkWeight = Mathf.MoveTowards(walkWeight, walking ? 1f : 0f, dt * 6f);

        stepTime = maxStepTime;
        standTime = 0f;
        if (walking)
        {
            float cyclesPerSecond = Mathf.Min(speed / Mathf.Lerp(slowStride, fastStride, speed / fastSpeed), 7f);
            stepTime = Mathf.Clamp(0.5f / cyclesPerSecond, minStepTime, maxStepTime);
            standTime = Mathf.Max(0f, 1f / cyclesPerSecond - stepTime);
            gait = Mathf.Repeat(gait + cyclesPerSecond * dt, 1f);
            nextFidget = fidgetInterval;
            return;
        }

        // Quieta: de tant en tant belluga una pota, i a cada fotograma es comprova si una altra ha quedat mal posada
        restCheck = (restCheck + 1) % legs.Length;
        if (fidgetInterval <= 0f || !onSurface) return;
        nextFidget -= dt;
        if (nextFidget > 0f) return;
        nextFidget = fidgetInterval * Random.Range(0.5f, 1.5f);
        Leg restless = legs[Random.Range(0, legs.Length)];
        if (restless.state != FootState.Planted) return;
        Vector2 offset = Random.insideUnitCircle * 0.18f;
        restless.wander = new Vector3(offset.x, 0f, offset.y);
        StartStep(restless, 0.3f, 0.3f);
    }

    // ---------- Peus ----------

    private void UpdateFoot(Leg leg, float dt)
    {
        // Les dues potes del davant agafen el fil, si hi arriben
        if (hanging && leg.pair == 0 && FindThreadGrip(leg, out Vector3 grip))
        {
            MoveFreely(leg, grip, poseSpeed * 1.5f, dt);
            return;
        }

        if (!onSurface)
        {
            if (leg.state == FootState.Planted && airTime < pushTime && !IsStrained(leg)) return;
            MoveFreely(leg, AirPose(leg), poseSpeed, dt);
            return;
        }

        switch (leg.state)
        {
            case FootState.Planted:
                leg.foot = leg.hold.Position;
                bool myTurn = walking && Mathf.Repeat(gait + leg.phase, 1f) < 0.5f;
                if (!myTurn) leg.steppedThisTurn = false;
                if ((myTurn && !leg.steppedThisTurn) || IsStrained(leg))
                {
                    leg.steppedThisTurn = myTurn;
                    leg.wander = Vector3.zero;
                    StartStep(leg, stepTime, stepHeight);
                }
                else if (!walking && legs[restCheck] == leg && IsMisplaced(leg)) StartStep(leg, maxStepTime, stepHeight * 0.6f);
                break;

            case FootState.Free:
                // Acaba d'aterrar o d'enganxar-se, o no trobava on posar el peu i ara potser sí
                if (FindFoothold(leg, out _)) StartStep(leg, Mathf.Min(stepTime, 0.1f), 0f);
                else MoveFreely(leg, leg.home + Vector3.down * 0.25f, poseSpeed, dt);
                break;
        }

        if (leg.state == FootState.Stepping) Step(leg, dt);
    }

    private void StartStep(Leg leg, float duration, float height)
    {
        leg.state = FootState.Stepping;
        leg.from = leg.foot;
        leg.progress = 0f;
        leg.duration = duration;
        leg.height = height;
    }

    private void Step(Leg leg, float dt)
    {
        leg.progress += dt / leg.duration;

        // El peu va on descansaria quan s'hi recolzi, i una mica més endavant: així, mentre el cos li passa per sobre,
        // queda tant davant com darrere del seu lloc de repòs
        if (leg.progress < 0.75f)
        {
            float remaining = (1f - leg.progress) * leg.duration;
            Vector3 travel = Vector3.ProjectOnPlane(velocity, bodyUp) * remaining;
            Quaternion turn = Quaternion.AngleAxis(Mathf.Min(angularVelocity.magnitude * Mathf.Rad2Deg * remaining, 40f), angularVelocity);
            Vector3 footVelocity = Vector3.ProjectOnPlane(velocity + Vector3.Cross(angularVelocity, bodyRotation * leg.home), bodyUp);
            Vector3 lead = Vector3.ClampMagnitude(footVelocity * (standTime * 0.5f), fastStride * 0.25f);
            if (!FindFoothold(leg, travel, turn, lead, out leg.hold) && !FindFoothold(leg, out leg.hold))
            {
                // Aquí no hi ha res on posar el peu: la pota queda penjant
                leg.local = Quaternion.Inverse(bodyRotation) * (leg.foot - transform.position);
                leg.state = FootState.Free;
                return;
            }
        }

        float t = Mathf.Clamp01(leg.progress);
        leg.foot = Vector3.Lerp(leg.from, leg.hold.Position, t * t * (3f - 2f * t)) + bodyUp * (leg.height * Mathf.Sin(t * Mathf.PI));
        if (t >= 1f)
        {
            leg.state = FootState.Planted;
            return;
        }

        // Mentre el peu és a l'aire, va amb el cos: la pota no s'estira mai més del compte
        Vector3 hip = body.TransformPoint(leg.hip);
        leg.foot = hip + Vector3.ClampMagnitude(leg.foot - hip, leg.reach);
    }

    // El peu no toca res: es mou amb el cos i va cap a una postura, de manera suau
    private void MoveFreely(Leg leg, Vector3 pose, float speed, float dt)
    {
        if (leg.state != FootState.Free)
        {
            leg.state = FootState.Free;
            leg.local = Quaternion.Inverse(bodyRotation) * (leg.foot - transform.position);
        }
        leg.local = Vector3.Lerp(leg.local, pose, 1f - Mathf.Exp(-speed * dt));
        leg.foot = transform.position + bodyRotation * leg.local;
    }

    private bool IsMisplaced(Leg leg)
    {
        // Només si les potes del costat i la de l'altra banda són a terra, perquè no s'aixequin totes alhora
        foreach (Leg other in legs)
        {
            int apart = Mathf.Abs(other.pair - leg.pair) + (other.side != leg.side ? 1 : 0);
            if (apart == 1 && other.state == FootState.Stepping) return false;
        }
        return FindFoothold(leg, out Foothold ideal) && Vector3.Distance(ideal.Position, leg.foot) > restTolerance;
    }

    // El peu no es pot quedar on és: la pota ja no hi arriba o, en un gir ràpid, es creuaria amb les altres
    private bool IsStrained(Leg leg)
    {
        Vector3 toFoot = leg.foot - body.TransformPoint(leg.hip);
        if (toFoot.sqrMagnitude > leg.reach * leg.reach) return true;
        if (Mathf.Abs(Vector3.Dot(angularVelocity, bodyUp)) < 2f) return false;

        Vector3 offset = Quaternion.Inverse(bodyRotation) * (leg.foot - transform.position);
        return Vector2.Angle(new Vector2(offset.x, offset.z), new Vector2(leg.home.x, leg.home.z)) > 60f;
    }

    private bool FindFoothold(Leg leg, out Foothold hold)
    {
        return FindFoothold(leg, Vector3.zero, Quaternion.identity, Vector3.zero, out hold);
    }

    // Busca on posar el peu quan el cos hagi avançat 'travel' i girat 'turn', a una distància 'lead' del seu lloc de repòs.
    // Si la superfície queda massa lluny (un tronc gruixut que es corba, una passa molt llarga), prova un punt més a prop del cos
    private bool FindFoothold(Leg leg, Vector3 travel, Quaternion turn, Vector3 lead, out Foothold hold)
    {
        Vector3 center = transform.position;
        Vector3 hip = center + travel + turn * (body.TransformPoint(leg.hip) - center);
        Vector3 home = center + travel + turn * (bodyRotation * (leg.home + leg.wander)) + lead;
        float reach = leg.reach * 0.96f; // Una mica menys del que arriba, perquè el genoll no quedi mai recte

        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!FeelSurface(home, out hold)) return false;
            Vector3 toFoot = hold.Position - hip;
            if (toFoot.sqrMagnitude < reach * reach) return true;

            float height = Vector3.Dot(toFoot, bodyUp);
            Vector3 outward = toFoot - bodyUp * height;
            float room = Mathf.Sqrt(Mathf.Max(0f, reach * reach - height * height));
            home -= outward * Mathf.Clamp01(1f - 0.98f * room / Mathf.Max(0.01f, outward.magnitude));
        }
        hold = default;
        return false;
    }

    // Busca la superfície a prop d'un punt. Ressegueix un camí de tres trams, com si la pota la palpés: del cos cap enfora (una paret),
    // avall (el terra) i, si no hi ha res, de sota cap endins (la vora d'una roca, un tronc, una branca)
    private bool FeelSurface(Vector3 home, out Foothold hold)
    {
        hold = default;
        Vector3 center = transform.position;
        Vector3 above = home + bodyUp * reachUp;
        Vector3 below = home - bodyUp * reachDown;

        bool found = Probe(center, above, out RaycastHit hit) || Probe(above, below, out hit);
        if (bridge != null && (!found || hit.transform == bridge.transform))
        {
            // Un pont és més estret que l'aranya: els peus agafen els fils de les vores
            Vector3 span = bridge.EndPoint - bridge.StartPoint;
            hold.bridge = bridge;
            hold.along = Mathf.Clamp01(Vector3.Dot(home - bridge.StartPoint, span) / span.sqrMagnitude);
            hold.side = Vector3.Dot(home - bridge.PointAt(hold.along), bridge.transform.right);
            hold.point = hold.Position;
        }
        else if (found || Probe(below, center - bodyUp * (bodyRadius + 0.3f), out hit))
        {
            hold.point = hit.point;
            hold.support = hit.transform;
            hold.supportPoint = hit.transform.InverseTransformPoint(hit.point);
        }
        else return false;
        return true;
    }

    private bool Probe(Vector3 from, Vector3 to, out RaycastHit hit)
    {
        return Physics.Linecast(from, to, out hit, footLayers, QueryTriggerInteraction.Ignore) && hit.transform != transform;
    }

    // Un punt dels fils del pont, seguint la corba que fan i el tremolor del moment (vegeu WebConnector, que els col·loca)
    private static Vector3 PointOnBridge(WebBridge bridge, float along, float side)
    {
        BoxCollider box = bridge.GetComponent<BoxCollider>();
        float edge = (box != null ? box.size.x : 1f) * 0.45f;
        side = Mathf.Clamp(side, -edge, edge);
        return bridge.PointAt(along) + bridge.transform.right * side + bridge.transform.up * (Mathf.Abs(side) * 0.15f);
    }

    // ---------- A l'aire ----------

    // On van els peus (respecte al cos) quan l'aranya no toca res
    private Vector3 AirPose(Leg leg)
    {
        Vector3 home = leg.home;
        Vector3 pose;
        if (hanging)
        {
            // Penjada del fil: les segones potes mig aixecades i les altres penjant, una mica endarrerides pel moviment
            if (leg.pair <= 1) pose = new Vector3(leg.side * 1.3f, -0.35f, leg.pair == 0 ? 1.6f : 1.05f);
            else pose = new Vector3(leg.side * 1.15f, -1.45f, leg.pair == 2 ? 0.05f : -0.85f);
            Vector3 drag = Quaternion.Inverse(bodyRotation) * velocity * -0.03f;
            pose += Vector3.ClampMagnitude(drag, 0.45f);
        }
        else
        {
            // Pujant, les potes queden enrere i juntes; caient, s'obren com un paracaigudes; a punt d'aterrar, baixen a buscar el terra
            Vector3 rising = new Vector3(home.x * 0.8f, home.y - 0.35f, home.z * 0.85f - 0.4f);
            Vector3 falling = new Vector3(home.x * 1.02f, home.y + 0.75f, home.z * 1.1f);
            pose = Vector3.Lerp(rising, falling, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, -5f, velocity.y)));
            pose = Vector3.Lerp(pose, home, landing);
        }

        // Un petit tremolor, diferent a cada pota, perquè no quedin rígides
        float time = Time.time * 5f + leg.pair * 1.7f + leg.side;
        return pose + new Vector3(Mathf.Sin(time), Mathf.Cos(time * 1.3f), Mathf.Sin(time * 0.8f)) * 0.05f;
    }

    // El punt del fil que agafa una de les potes del davant, respecte al cos. Mentre el fil es recull, s'hi enfilen alternant-se
    private bool FindThreadGrip(Leg leg, out Vector3 grip)
    {
        Vector3 thread = Quaternion.Inverse(bodyRotation) * (swinging.AttachPoint - transform.position);
        float length = thread.magnitude;
        grip = Vector3.zero;
        if (length < 1.2f) return false;
        thread /= length;

        // Si el fil surt cap enrere o cap avall, no s'hi arriba sense travessar el cos
        if (thread.y < -0.35f || (thread.z < -0.35f && thread.y < 0.6f)) return false;

        // Si el fil surt cap endavant, s'agafa més lluny, per davant del cap
        float climb = Mathf.Sin((reeled / 0.9f + (leg.side > 0f ? 0.5f : 0f)) * 2f * Mathf.PI) * 0.22f;
        float distance = Mathf.Lerp(1.3f, 2f, Mathf.Clamp01(thread.z)) + climb;
        grip = thread * Mathf.Min(distance, length - 0.1f) + Vector3.right * (leg.side * 0.05f);
        return true;
    }

    // ---------- Cinemàtica inversa ----------

    // Dobla el fèmur i la tíbia perquè la punta de la pota quedi on ha de ser el peu. El maluc, el genoll i el peu formen un triangle
    // del qual es coneixen els tres costats (les llargades dels dos ossos i la distància del maluc al peu), i el teorema del cosinus
    // en dona l'angle. Es calcula en l'espai de l'os del cos, i així també funciona mentre SpiderBodyAnimator aixafa o estira el model
    private void BendLeg(Leg leg)
    {
        float a = leg.femurLength;
        float b = leg.tibiaLength;
        Vector3 toFoot = body.InverseTransformPoint(leg.foot) - leg.hip;
        float distance = Mathf.Clamp(toFoot.magnitude, Mathf.Abs(a - b) * 1.05f + 1f, (a + b) * 0.995f);
        Vector3 direction = toFoot.normalized;
        Vector3 normal = BendNormal(direction, leg.pole);

        float cosine = Mathf.Clamp((a * a + distance * distance - b * b) / (2f * a * distance), -1f, 1f);
        Vector3 bend = Vector3.Cross(normal, direction); // Cap on surt el genoll
        Vector3 knee = direction * (a * cosine) + bend * (a * Mathf.Sqrt(1f - cosine * cosine));
        Vector3 shin = direction * distance - knee;

        leg.femur.localRotation = Quaternion.LookRotation(knee, normal) * leg.femurRest;
        leg.tibia.localRotation = Quaternion.Inverse(leg.femur.localRotation) * Quaternion.LookRotation(shin, normal) * leg.tibiaRest;
    }

    // Perpendicular al pla on es doblega la pota (el que formen la línia del maluc al peu i la direcció del genoll)
    private static Vector3 BendNormal(Vector3 toFoot, Vector3 pole)
    {
        return Vector3.Cross(toFoot, pole).normalized;
    }

    // ---------- Cap i abdomen ----------

    // El cap mira cap on gira l'aranya (i, quan està quieta, a una banda i a l'altra) i l'abdomen, que pesa més, sempre va una mica endarrerit
    private void AnimateHeadAndAbdomen(float dt)
    {
        float turn = Vector3.Dot(angularVelocity, bodyUp) * Mathf.Rad2Deg; // Graus per segon; positiu = cap a la dreta
        float rise = Vector3.Dot(velocity, bodyUp);
        float quiet = onSurface ? 1f - walkWeight : 0f;
        float time = Time.time;
        float step = gait * 2f * Mathf.PI;

        Vector2 headTarget = new Vector2(
            (Mathf.PerlinNoise(time * 0.45f, 3f) - 0.5f) * 14f * quiet,
            Mathf.Clamp(turn * 0.07f, -20f, 20f) + (Mathf.PerlinNoise(time * 0.35f, 7f) - 0.5f) * 40f * quiet);
        Vector2 abdomenTarget = new Vector2(
            Mathf.Clamp(rise * 1.5f, -12f, onSurface ? 4f : 14f) + Mathf.Sin(step * 2f) * 1.2f * walkWeight + Mathf.Sin(time * 2f) * quiet,
            Mathf.Clamp(-turn * 0.05f, -15f, 15f) + Mathf.Sin(step) * 2.5f * walkWeight);

        Spring(ref headAngles, ref headSpeed, headTarget, 140f, 18f, dt);
        Spring(ref abdomenAngles, ref abdomenSpeed, abdomenTarget, 90f, 9f, dt);
        head.localRotation = headRest * Quaternion.Euler(headAngles.x, headAngles.y, 0f);
        abdomen.localRotation = abdomenRest * Quaternion.Euler(abdomenAngles.x, abdomenAngles.y, 0f);
    }

    private static void Spring(ref Vector2 value, ref Vector2 speed, Vector2 target, float stiffness, float damping, float dt)
    {
        speed += (stiffness * (target - value) - damping * speed) * dt;
        value += speed * dt;
    }
}
