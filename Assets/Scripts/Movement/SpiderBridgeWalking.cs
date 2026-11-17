using UnityEngine;

// L'aranya camina pels ponts de teranyina com per un fil: només d'un extrem a l'altre, sempre per sobre i pel mig.
// No en cau pels costats, no s'hi queda penjada per sota i no s'enganxa al cantó del pont.
//  - Hi puja si és a prop d'un extrem (escalant un tronc o caminant per terra) i el joystick apunta cap al pont,
//    o si hi cau a sobre a poc a poc (si hi cau de molt amunt, el pont fa de llit elàstic i la rebota).
//  - S'hi mou com quan camina, segons la càmera: va cap a l'extrem on s'empeny el joystick. Empènyer de costat no fa res.
//  - En arribar a l'altre extrem, continua per on està enganxat el pont: si és terra, camina; si és un tronc o una branca, hi escala.
//  - Amb Espai, salta del pont. Si el pont desapareix o es dispara un fil per balancejar-se, també el deixa.
// L'afegeix sol SpiderClimbing
[RequireComponent(typeof(Rigidbody))]
public class SpiderBridgeWalking : MonoBehaviour
{
    [Tooltip("Velocitat pel pont (m/s). Mantenint Córrer, més ràpid")]
    public float walkSpeed = 4.5f;
    public float sprintMultiplier = 1.6f;
    [Tooltip("Acceleració (m/s²) amb què arrenca i frena")]
    public float acceleration = 25f;
    [Tooltip("Distància a un extrem del pont (a més del radi del cos) a la qual l'aranya hi pot pujar")]
    public float enterReach = 0.8f;
    [Tooltip("Com d'alineat ha d'estar el joystick amb el pont per pujar-hi (1 = del tot; 0,6 = uns 53°)")]
    [Range(0f, 1f)] public float alignment = 0.6f;
    [Tooltip("Velocitat del salt per sortir del pont (m/s): amunt i endavant")]
    public float jumpUp = 7f;
    public float jumpForward = 2f;

    public bool IsOnBridge => onBridge && bridge != null;
    public bool IsMoving => IsOnBridge && Mathf.Abs(speed) > 0.3f;
    public Vector3 BridgeAxis => IsOnBridge ? (bridge.EndPoint - bridge.StartPoint).normalized : Vector3.zero;

    private const float EndGap = 0.1f; // Marge entre el cos i la superfície on s'enganxa el pont
    private const float Skin = 0.05f;  // Marge entre el cos i el pont

    private Rigidbody rb;
    private Collider body;
    private float bodyRadius = 1f;
    private SpiderClimbing climbing;
    private SpiderLocomotion locomotion;
    private SpiderSwingingSimple swinging;
    private SpiderBodyAnimator bodyAnimator;
    private InputReader input;
    private int bridgeLayerMask;

    private WebBridge bridge;
    private bool onBridge;          // Per saber si el pont ha desaparegut mentre hi era
    private float t;                // On és al llarg del pont: 0 a l'inici i 1 al final
    private float speed;            // m/s al llarg del pont: positiva cap al final, negativa cap a l'inici
    private int facing = 1;
    private int heldSign;           // Cap a quin extrem va mentre es manté premut el joystick
    private int walkOffEnd;         // Extrem on el pont s'acaba a terra i l'aranya hi va (1 = final, -1 = inici)
    private Vector2 heldInput;
    private Vector2 moveInput;
    private bool sprinting;
    private Vector3 entryOffset;    // En pujar-hi, l'aranya va d'on era fins al pont a poc a poc (sense salts)
    private float stepTimer;
    private float enterBlockedUntil;
    private readonly System.Collections.Generic.List<Collider> passThrough = new System.Collections.Generic.List<Collider>(); // Ponts que l'aranya travessa ara

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        body = GetComponent<Collider>();
        climbing = GetComponent<SpiderClimbing>();
        locomotion = GetComponent<SpiderLocomotion>();
        swinging = GetComponent<SpiderSwingingSimple>();
        bodyAnimator = GetComponent<SpiderBodyAnimator>();
        bridgeLayerMask = 1 << LayerMask.NameToLayer("Climbing"); // La capa dels ponts (WebConnector)
    }

    void Start()
    {
        if (body != null && body.bounds.extents.y > 0f) bodyRadius = body.bounds.extents.y;

        input = climbing != null ? climbing.InputSource : null;
        if (input != null)
        {
            input.moveEvent += HandleMove;
            input.jumpEvent += HandleJump;
            input.sprintStartedEvent += StartSprint;
            input.sprintCanceledEvent += StopSprint;
        }
    }

    void OnDestroy()
    {
        if (input == null) return;
        input.moveEvent -= HandleMove;
        input.jumpEvent -= HandleJump;
        input.sprintStartedEvent -= StartSprint;
        input.sprintCanceledEvent -= StopSprint;
    }

    private void HandleMove(Vector2 value) => moveInput = value;
    private void StartSprint() => sprinting = true;
    private void StopSprint() => sprinting = false;

    void FixedUpdate()
    {
        if (climbing == null) return;
        UpdateBridgeCollisions();

        if (onBridge && bridge == null)
        {
            // El pont ha desaparegut (per exemple, en fer-ne un de nou quan hi ha límit de ponts)
            LeaveToAir(Vector3.zero);
            return;
        }

        if (!onBridge)
        {
            TryEnter();
            return;
        }

        if (swinging != null && swinging.IsWebAttached)
        {
            // S'ha disparat un fil per balancejar-se: mana el fil
            LeaveToAir(Vector3.zero);
            return;
        }

        WalkAlong();
    }

    // --- Pujar al pont ---

    private void TryEnter()
    {
        if (Time.time < enterBlockedUntil || climbing.Suspended) return;
        if (swinging != null && swinging.IsWebAttached) return;

        Vector2 stick = Vector2.ClampMagnitude(moveInput, 1f);
        Vector3 position = rb.position;
        float reach = bodyRadius + enterReach;

        // 1. A prop d'un extrem (escalant un tronc o caminant per terra), empenyent cap al pont
        if (stick.sqrMagnitude > 0.04f)
        {
            foreach (WebBridge candidate in WebBridge.All)
            {
                if (candidate == null || candidate.Length < 1f) continue;
                Vector3 axis = (candidate.EndPoint - candidate.StartPoint).normalized;
                if ((position - candidate.StartPoint).sqrMagnitude < reach * reach && Agreement(stick, axis) > alignment)
                {
                    Enter(candidate, 0f, 1);
                    return;
                }
                if ((position - candidate.EndPoint).sqrMagnitude < reach * reach && Agreement(stick, -axis) > alignment)
                {
                    Enter(candidate, 1f, -1);
                    return;
                }
            }
        }

        // 2. Hi cau a sobre. Si cau de molt amunt, no: el pont la fa rebotar (WebBridge)
        if (climbing.IsClimbing) return;
        if (!Physics.Raycast(position, Vector3.down, out RaycastHit hit, bodyRadius + 0.35f, bridgeLayerMask, QueryTriggerInteraction.Ignore)) return;
        WebBridge landed = hit.collider.GetComponent<WebBridge>();
        if (landed == null || Vector3.Dot(hit.normal, landed.transform.up) < 0.5f || rb.linearVelocity.y > 0.5f) return;
        if (landed.IsBouncy && -rb.linearVelocity.y > landed.BounceThreshold) return;

        // Al tros de pont que toca on s'enganxa (un tronc, una plataforma), no: és com ser a terra o al tronc.
        // Si no, en baixar del pont per un extrem, hi tornaria a pujar
        float landT = landed.ClosestT(position);
        float margin = EndMargin(landed);
        if (landT <= margin || landT >= 1f - margin) return;

        int direction = Vector3.Dot(rb.rotation * Vector3.forward, landed.EndPoint - landed.StartPoint) >= 0f ? 1 : -1;
        Enter(landed, landT, direction);
    }

    private void Enter(WebBridge candidate, float startT, int direction)
    {
        bridge = candidate;
        onBridge = true;

        float tMin = EndMargin();
        t = Mathf.Clamp(startT, tMin, 1f - tMin);
        facing = direction;
        speed = 0f;
        heldSign = 0;
        walkOffEnd = 0;

        climbing.SuspendForBridge();
        if (locomotion != null) locomotion.enabled = false;
        rb.useGravity = false;
        rb.linearVelocity = Vector3.zero;
        entryOffset = rb.position - SurfacePosition(t);

        AudioManager.Play("grab", 0.5f);
        bridge.Wobble(0.15f);
        UpdateBridgeCollisions();
    }

    // Escalant o caminant per un pont, l'aranya no xoca amb els ponts: el col·lisionador d'un pont és una caixa recta i prima
    // que la deixaria encallada en passar per on s'enganxa (és molt més gran que el pont), i la teranyina es penja pel mig.
    // Caminant per terra o a l'aire, sí que hi xoca (per caure-hi a sobre i rebotar-hi), quan ja no s'hi toca
    private void UpdateBridgeCollisions()
    {
        if (body == null) return;

        if (onBridge || climbing.IsClimbing)
        {
            foreach (WebBridge candidate in WebBridge.All)
            {
                Collider bridgeBox = candidate != null ? candidate.BridgeCollider : null;
                if (bridgeBox == null || passThrough.Contains(bridgeBox)) continue;
                Physics.IgnoreCollision(body, bridgeBox, true);
                passThrough.Add(bridgeBox);
            }
            return;
        }

        for (int i = passThrough.Count - 1; i >= 0; i--)
        {
            Collider bridgeBox = passThrough[i];
            if (bridgeBox == null)
            {
                passThrough.RemoveAt(i);
                continue;
            }
            Transform other = bridgeBox.transform;
            if (Physics.ComputePenetration(body, rb.position, rb.rotation, bridgeBox, other.position, other.rotation, out _, out _)) continue;
            Physics.IgnoreCollision(body, bridgeBox, false);
            passThrough.RemoveAt(i);
        }
    }

    // --- Caminar pel pont ---

    private void WalkAlong()
    {
        float deltaTime = Time.fixedDeltaTime;
        float length = Mathf.Max(bridge.Length, 0.01f);
        Vector3 axis = (bridge.EndPoint - bridge.StartPoint) / length;
        Vector3 up = bridge.transform.up;
        float tMin = EndMargin();

        // Cap a quin extrem vol anar: es decideix en prémer i es manté mentre es prem (encara que la càmera giri)
        Vector2 stick = Vector2.ClampMagnitude(moveInput, 1f);
        if (stick.sqrMagnitude < 0.01f)
        {
            heldSign = 0;
        }
        else if (heldSign == 0 || Vector2.Angle(stick, heldInput) > 50f)
        {
            float agreement = Agreement(stick, axis);
            heldSign = agreement > 0.3f ? 1 : agreement < -0.3f ? -1 : 0; // Empènyer de costat no fa res
            heldInput = stick;
        }

        float wanted = heldSign * walkSpeed * (sprinting ? sprintMultiplier : 1f) * PlayerUpgrades.RunSpeedMultiplier * stick.magnitude;
        speed = Mathf.MoveTowards(speed, wanted, acceleration * deltaTime);
        if (heldSign != 0) facing = heldSign;

        // En arribar a un extrem (si s'hi empeny), continua per on està enganxat el pont:
        //  - un tronc o una branca: s'hi enganxa i continua escalant;
        //  - terra: camina fins a l'extrem del pont (ja és a sobre del terra) i allà continua caminant;
        //  - res més (una paret on no es pot escalar): s'atura abans de tocar-la
        t += speed * deltaTime / length;
        int end = speed > 0f && t >= 1f - tMin ? 1 : speed < 0f && t <= tMin ? -1 : 0;
        if (end != 0 && walkOffEnd != end && heldSign == end)
        {
            EndAction action = ClassifyEnd(axis * end, out RaycastHit hit);
            if (action == EndAction.Climb)
            {
                LeaveBridgeState();
                climbing.AttachFromBridge(hit.point, hit.normal, axis * end, up);
                return;
            }
            if (action == EndAction.Walk) walkOffEnd = end;
        }

        if (t > tMin && t < 1f - tMin) walkOffEnd = 0; // Ha tornat cap al mig del pont
        float lowLimit = walkOffEnd < 0 ? 0f : tMin;
        float highLimit = walkOffEnd > 0 ? 1f : 1f - tMin;
        if ((walkOffEnd > 0 && t >= 1f) || (walkOffEnd < 0 && t <= 0f))
        {
            LeaveToGround();
            return;
        }
        if (t > highLimit || t < lowLimit)
        {
            t = Mathf.Clamp(t, lowLimit, highLimit);
            speed = 0f;
        }

        entryOffset = Vector3.MoveTowards(entryOffset, Vector3.zero, 5f * deltaTime);
        rb.linearVelocity = Vector3.zero;
        rb.MovePosition(SurfacePosition(t) + entryOffset);
        rb.MoveRotation(Quaternion.Slerp(rb.rotation, Quaternion.LookRotation(axis * facing, up), deltaTime * 10f));

        // Les passes sonen i fan tremolar la teranyina
        if (Mathf.Abs(speed) > 0.5f)
        {
            stepTimer -= deltaTime;
            if (stepTimer <= 0f)
            {
                AudioManager.Play("step", 0.35f, 0.1f);
                bridge.Wobble(0.06f);
                stepTimer = 0.18f / (sprinting ? sprintMultiplier : 1f);
            }
        }
    }

    // On va el centre del cos: sobre els fils (que es pengen i tremolen), a la distància del radi del cos
    private Vector3 SurfacePosition(float along)
    {
        return bridge.PointAt(along) + bridge.transform.up * (bodyRadius + Skin);
    }

    // Fins on pot arribar el centre del cos sense ficar-se a la superfície on s'enganxa el pont
    private float EndMargin()
    {
        return EndMargin(bridge);
    }

    private float EndMargin(WebBridge target)
    {
        return Mathf.Min(0.5f, (bodyRadius + EndGap) / Mathf.Max(target.Length, 0.01f));
    }

    // Quant coincideix el joystick (relatiu a la càmera, com quan camina) amb una direcció del pont: 1 = igual, -1 = al revés
    private float Agreement(Vector2 stick, Vector3 axis)
    {
        if (stick.sqrMagnitude < 0.0001f) return 0f;
        Transform view = Camera.main != null ? Camera.main.transform : transform;
        Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
        Vector3 right = Vector3.ProjectOnPlane(view.right, Vector3.up);
        Vector3 intent = forward.normalized * stick.y + right.normalized * stick.x;

        Vector3 flatAxis = new Vector3(axis.x, 0f, axis.z);
        if (flatAxis.magnitude > 0.35f && intent.sqrMagnitude > 0.0001f) return Vector3.Dot(intent.normalized, flatAxis.normalized);

        // Pont gairebé vertical: W és amunt i S és avall
        return stick.normalized.y * Mathf.Sign(axis.y);
    }

    // --- Baixar del pont ---

    private enum EndAction { Stop, Climb, Walk }

    // Què hi ha al final del pont, cap on va l'aranya: un tronc o una branca (s'hi enganxa), terra (hi camina)
    // o res on continuar (una paret on no es pot escalar: s'atura)
    private EndAction ClassifyEnd(Vector3 travel, out RaycastHit hit)
    {
        int climbable = climbing.ClimbableLayers.value;
        int ground = climbing.groundLayers.value;
        Vector3 from = rb.position;

        // Davant: la superfície on s'acaba el pont (un tronc, una paret, un pendent...)
        if (!WebBridge.RaycastIgnoringBridges(from, travel, out hit, bodyRadius + 1.2f, climbable | ground))
        {
            // Si no n'hi ha, terra una mica més enllà (el pont s'acaba a sobre d'una plataforma o d'una branca)
            Vector3 flatTravel = Vector3.ProjectOnPlane(travel, Vector3.up);
            if (flatTravel.sqrMagnitude < 0.0001f) return EndAction.Stop;
            Vector3 ahead = from + flatTravel.normalized * (bodyRadius + 0.3f);
            if (!WebBridge.RaycastIgnoringBridges(ahead, Vector3.down, out hit, bodyRadius * 2f + 1f, climbable | ground)) return EndAction.Stop;
        }

        int layer = 1 << hit.collider.gameObject.layer;
        if ((ground & layer) != 0 && hit.normal.y > climbing.walkableGroundUp) return EndAction.Walk;
        if ((climbable & layer) != 0) return EndAction.Climb;
        return EndAction.Stop;
    }

    // Ja és a sobre del terra (a l'extrem del pont): continua caminant, sense l'impuls del pont
    private void LeaveToGround()
    {
        LeaveBridgeState();
        climbing.ResumeAfterBridge();
        if (locomotion != null) locomotion.enabled = true;
        rb.useGravity = true;
        rb.linearVelocity = Vector3.zero;
    }

    private void LeaveToAir(Vector3 velocityChange)
    {
        LeaveBridgeState();
        climbing.ResumeAfterBridge();
        if (locomotion != null) locomotion.enabled = true;
        rb.useGravity = true;
        rb.linearVelocity = Vector3.zero;
        if (velocityChange != Vector3.zero) rb.AddForce(velocityChange, ForceMode.VelocityChange);
    }

    private void LeaveBridgeState()
    {
        bridge = null;
        onBridge = false;
        speed = 0f;
        heldSign = 0;
        walkOffEnd = 0;
        entryOffset = Vector3.zero;
        enterBlockedUntil = Time.time + 0.5f;
    }

    // Amb Espai salta del pont, amunt i endavant
    private void HandleJump()
    {
        if (!IsOnBridge) return;

        Vector3 forward = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, Vector3.up);
        forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.zero;
        float carry = Mathf.Abs(speed);
        LeaveToAir(Vector3.up * jumpUp + forward * (jumpForward + carry * 0.5f));
        AudioManager.Play("jump");
        if (bodyAnimator != null) bodyAnimator.OnJump();
    }
}
