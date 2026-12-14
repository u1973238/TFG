using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class SpiderClimbing : MonoBehaviour
{
    [Header("Configuració d'Escalada")]
    public LayerMask climbableLayers;
    public float detectionRange = 0.8f;
    public float climbSpeed = 4f;
    public float sprintClimbMultiplier = 1.6f; // Mantenint Córrer, l'aranya escala més ràpid
    public float rotationSpeed = 12f;

    [Header("Adherència a la Superfície")]
    public float surfaceStickTime = 0.25f; // Temps que l'aranya aguanta sense detectar la superfície abans de deixar-la anar
    public float surfaceSnapSpeed = 5f; // Velocitat màxima amb què es corregeix la distància a la superfície
    public float surfaceSkin = 0.05f; // Petit marge entre el cos i la superfície

    [Header("Controls quan escala")]
    [Tooltip("Acceleració (m/s²) amb què l'aranya arrenca i frena quan escala")]
    public float climbAcceleration = 30f;
    [Tooltip("Graus que ha de girar el joystick per tornar a calcular la direcció. Si gira menys, la direcció es conserva i gira amb la superfície (cantonades, troncs)")]
    public float inputChangeAngle = 35f;
    [Tooltip("Graus per segon que la càmera pot corregir la direcció mentre es manté premuda (a terra i als sostres, com quan camina)")]
    public float cameraSteerSpeed = 120f;
    [Tooltip("Capes del terra on l'aranya camina (no escala): si hi arriba escalant i és prou pla, es posa dreta i camina")]
    public LayerMask groundLayers = 1 << 3; // Walkable
    [Tooltip("El terra més pla que això és per caminar: en arribar-hi escalant, l'aranya es posa dreta (i, si també és de les capes per escalar, no s'hi enganxa). 1 = del tot pla; 0,8 = uns 37° de pendent")]
    [Range(0.5f, 1f)] public float walkableGroundUp = 0.8f;
    [Tooltip("A quina distància (a més del radi del cos) l'aranya comença a passar a una superfície que té al davant (cantonades de dins)")]
    public float innerCornerReach = 0.45f;
    [Tooltip("Si la càmera mira la paret de cara (a menys d'aquests graus), W puja. Si la mira més de costat, W va cap on mira la càmera")]
    [Range(0f, 90f)] public float faceUpAngle = 40f;
    [Tooltip("A partir d'aquests graus, W va del tot cap on mira la càmera (entre aquest angle i l'anterior, en diagonal)")]
    [Range(0f, 90f)] public float lookAlongAngle = 75f;

    [Header("Referències Visuals i de Càmera")]
    [SerializeField] private Transform characterMesh;
    [SerializeField] private Transform cam;

    [Header("Ajustos del Model Visual a la Paret")]
    public Vector3 climbingRotationOffset = new Vector3(0, 90, 0);

    private Rigidbody rb;
    private SpiderLocomotion locomotion;
    private bool isClimbing = false;
    private Vector3 wallNormal = Vector3.up;
    private Vector2 moveInput;
    private float currentClimbMultiplier = 1f;
    private float climbBlockedUntil;
    private float climbStepTimer;

    private SpiderSwingingSimple swinging;
    private SpiderBodyAnimator bodyAnimator;
    private float bodyRadius = 1f;

    // El model visual de l'aranya (el fa servir també SpiderBodyAnimator)
    public Transform CharacterMesh => characterMesh;
    public bool IsClimbing => isClimbing;
    // Per a la càmera: la superfície on és l'aranya, si s'hi mou i quanta estona fa que s'hi ha enganxat
    public Vector3 SurfaceNormal => wallNormal;
    public bool IsMovingOnSurface => isClimbing && moveInput.sqrMagnitude > 0.01f;
    public float TimeOnSurface => isClimbing ? Time.time - climbStartTime : 0f;
    private float lastSurfaceTime;
    private bool hasSurfaceHit;
    private Vector3 surfacePoint;
    private Vector3 surfaceHitNormal;
    private Collider surfaceCollider;
    private const float overhangReachTime = 0.35f; // Segons que té per arribar a una paret que comença més amunt que ella
    private bool startedBelow; // S'acaba d'enganxar a una paret d'aquestes

    // Direcció de moviment sobre la superfície mentre es manté premuda la mateixa direcció
    private Vector3 heldDirection;
    private Vector2 heldInput;
    private Vector3 heldNormal = Vector3.up;
    private Vector3 climbVelocity;
    private Vector3 lastStepNormal = Vector3.up;
    private float climbStartTime;

    private Quaternion groundInitialLocalRotation;

    [Header("CONFIGURACIÓ DEL SALT DE PARET")]
    [SerializeField] private InputReader inputReader;
    [SerializeField] private float forcaSaltAmunt = 8f; 
    [SerializeField] private float forcaSaltEnrere = 10f; 
    [SerializeField] private float cooldownTornarAEscalar = 0.25f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        locomotion = GetComponent<SpiderLocomotion>();
        swinging = GetComponent<SpiderSwingingSimple>();
    }
    void Start()
    {
        isClimbing = false;
        wallNormal = Vector3.up;

        // Radi del cos de l'aranya, per saber a quina distància de la superfície l'hem de mantenir
        Collider bodyCollider = GetComponent<Collider>();
        if (bodyCollider != null && bodyCollider.bounds.extents.y > 0f) bodyRadius = bodyCollider.bounds.extents.y;

        if (locomotion != null)
        {
            locomotion.enabled = true; // Assegurem que el locomotion comenci activat
            // Em donava problemes a la hora d'inicar el joc que el locomotion estigués desactivat, així que ho deixo activat per defecte i només el desactivo quan escalem.
        }
        if (characterMesh != null) {
            groundInitialLocalRotation = characterMesh.localRotation;
        }

        if (inputReader != null)
        {
            inputReader.jumpEvent += ExecutarSaltDeParet; // Substitoeixo 'jumpEvent'
            inputReader.moveEvent += HandleMoveInput; // El moviment per la paret també arriba des de l'InputReader
            inputReader.sprintStartedEvent += StartSprintClimb;
            inputReader.sprintCanceledEvent += StopSprintClimb;
        }

        // Si no hi ha la càmera a l'inspector, la busquem
        if (cam == null && Camera.main != null)
        {
            cam = Camera.main.transform;
        }

        if (characterMesh != null)
        {
            groundInitialLocalRotation = characterMesh.localRotation;
        }
    }

    void FixedUpdate()
    {
        DetectWall();

        if (isClimbing)
        {
            ExecuteClimbBehavior();
        }
        else
        {
            ResetMeshRotation();
        }
    }

    private void DetectWall()
    {
        hasSurfaceHit = false;

        // Just després d'un salt de paret esperem uns instants abans de tornar-nos a enganxar
        if (!isClimbing && Time.time < climbBlockedUntil) return;

        bool hitSomething = false;
        startedBelow = false;
        bool reachedGround = false; // Escalant, té terra per caminar just al davant
        RaycastHit hitInfo;
        Vector3 targetNormal = wallNormal;

        // Fem servir la posició i la rotació del Rigidbody (amb la interpolació activa, el Transform va un pas de física endarrerit)
        Vector3 bodyPosition = rb.position;
        Vector3 bodyForward = rb.rotation * Vector3.forward;
        Vector3 bodyUp = rb.rotation * Vector3.up;

        // Calculem l'origen una mica separat de la paret per evitar falsos negatius
        Vector3 rayOrigin = bodyPosition + wallNormal * 0.2f;
        float adjustedRange = detectionRange + 0.2f;

        if (!isClimbing)
        {
            Debug.DrawRay(bodyPosition, bodyForward * detectionRange, Color.blue);
            hitSomething = Physics.Raycast(bodyPosition, bodyForward, out hitInfo, detectionRange, climbableLayers);
            // Al terra pla o amb poc pendent no s'hi enganxa: hi camina (SpiderLocomotion)
            if (hitSomething && IsWalkableGround(hitInfo)) hitSomething = false;
            if (hitSomething) targetNormal = hitInfo.normal;
            // Els ponts de teranyina també s'escalen, com una paret: s'hi enganxa en tocar-los per sobre o per sota
            else if (TouchingBridge(bodyPosition, out Vector3 bridgeNormal))
            {
                hitSomething = true;
                targetNormal = bridgeNormal;
            }
            // I els troncs que són més amples que el seu peu
            else if (OverhangAhead(bodyPosition, bodyForward, out Vector3 overhangNormal))
            {
                hitSomething = true;
                targetNormal = overhangNormal;
            }
        }
        else
        {
            // Triple detecció adaptativa per a angles, sostres i relleus
            // Sota la panxa
            if (Physics.Raycast(rayOrigin, -wallNormal, out RaycastHit hitBelly, adjustedRange, climbableLayers))
            {
                hitSomething = true;
                targetNormal = hitBelly.normal;

                // Guardem el punt de contacte per mantenir l'aranya enganxada a la superfície (adherència)
                hasSurfaceHit = true;
                surfacePoint = hitBelly.point;
                surfaceHitNormal = hitBelly.normal;
                surfaceCollider = hitBelly.collider;
            }

            // Diagonal davant-avall (per saltar cantonades)
            Vector3 diagonalDir = (bodyForward - bodyUp).normalized;
            if (Physics.Raycast(rayOrigin, diagonalDir, out RaycastHit hitDiag, adjustedRange * 1.3f, climbableLayers))
            {
                hitSomething = true;
                targetNormal = hitDiag.normal;
            }

            // Davant de l'aranya, a prop: una cantonada de dins (de la paret al sostre, d'un tronc a una branca...).
            // Mana sobre la diagonal, que tocaria la paret on ja és i la deixaria encallada a la cantonada.
            // Si el que hi ha al davant és terra per caminar (per exemple, en baixar d'un tronc), l'aranya hi baixa i camina
            int frontLayers = climbableLayers.value | groundLayers.value;
            if (Physics.Raycast(rayOrigin, bodyForward, out RaycastHit hitFront, bodyRadius + innerCornerReach, frontLayers))
            {
                if (IsWalkableGround(hitFront)) reachedGround = true;
                else if ((climbableLayers.value & (1 << hitFront.collider.gameObject.layer)) != 0)
                {
                    hitSomething = true;
                    targetNormal = hitFront.normal;
                }
            }

            // Cantonades exteriors (per exemple, en arribar dalt d'una paret o en voltar una branca):
            // des d'un punt davant i per sota de la superfície mirem enrere per trobar la cara de l'altra banda
            if (!hitSomething)
            {
                Vector3 wrapOrigin = bodyPosition + bodyForward * (bodyRadius + 0.3f) - wallNormal * (bodyRadius + 0.5f);
                if (Physics.Raycast(wrapOrigin, -bodyForward, out RaycastHit hitWrap, bodyRadius + 0.8f, climbableLayers))
                {
                    hitSomething = true;
                    targetNormal = hitWrap.normal;
                }
            }
        }

        // En arribar a terra pla escalant (en baixar d'un tronc o d'una paret, o en pujar dalt d'una roca), l'aranya es posa dreta i camina
        bool onWalkableGround = hasSurfaceHit && IsGround(surfaceCollider) && surfaceHitNormal.y > walkableGroundUp;
        if (isClimbing && !IsWebAttached() && (reachedGround || onWalkableGround))
        {
            StopClimbing();
            climbBlockedUntil = Time.time + cooldownTornarAEscalar;
            return;
        }

        if (hitSomething)
        {
            lastSurfaceTime = Time.time;

            if (!isClimbing)
            {
                // En enganxar-nos fem servir directament la normal de la paret nova; si no, els primers instants
                // el raig de la panxa apuntaria cap a la superfície anterior. El cos ja gira suaument per separat
                wallNormal = targetNormal;
                StartClimbing();

                // Si la paret comença més amunt que l'aranya, triga una mica a arribar-hi
                if (startedBelow) lastSurfaceTime = Time.time + overhangReachTime;
            }
            else
            {
                wallNormal = Vector3.Slerp(wallNormal, targetNormal, Time.fixedDeltaTime * rotationSpeed);
            }
        }
        else if (isClimbing)
        {
            // No deixem anar la superfície per un sol raig fallit (cantonades, sostres corbats, juntes de la malla):
            // només si fa una estona que no la trobem. Si hi ha un fil enganxat, el fil mana i es deixa anar de seguida
            float stickTime = IsWebAttached() ? 0f : surfaceStickTime;
            if (Time.time - lastSurfaceTime > stickTime) StopClimbing();
        }
    }

    // El peu de molts arbres és més estret que el tronc: hi queda un espai i el raig del davant hi passa per sota. L'aranya s'hi
    // ficaria a sota i el tronc l'enfonsaria a terra. Per això, si hi camina de cara, mirem també just per sobre de la seva esquena
    private bool OverhangAhead(Vector3 bodyPosition, Vector3 bodyForward, out Vector3 normal)
    {
        normal = Vector3.up;
        if (moveInput.sqrMagnitude < 0.01f || IsWebAttached() || locomotion == null || !locomotion.IsGrounded) return false;

        Vector3 aboveBack = bodyPosition + Vector3.up * (bodyRadius + 0.2f);
        if (!Physics.Raycast(aboveBack, bodyForward, out RaycastHit hit, detectionRange, climbableLayers, QueryTriggerInteraction.Ignore)) return false;
        if (hit.normal.y > 0.1f || Vector3.Dot(hit.normal, bodyForward) > -0.5f) return false;
        if (hit.collider.TryGetComponent(out WebBridge _)) return false; // Per sota dels ponts s'hi passa
        normal = hit.normal;
        startedBelow = true;
        return true;
    }

    private bool IsWebAttached()
    {
        return swinging != null && swinging.IsWebAttached;
    }

    // Els ponts de teranyina s'escalen com una paret, però l'aranya no els té mai al davant (hi és a sobre o a sota)
    // i el raig del davant no els troba. S'hi enganxa quan hi cau o hi camina per sobre, o quan hi arriba per sota pujant;
    // a partir d'aquí, s'hi mou com per qualsevol paret. Si no, s'hi quedaria dreta com a terra i, si el pont fa pendent, hi lliscaria
    private bool TouchingBridge(Vector3 bodyPosition, out Vector3 normal)
    {
        normal = Vector3.up;
        if (IsWebAttached()) return false;
        float verticalSpeed = rb.linearVelocity.y;

        // Per sobre (si no se n'està allunyant, per exemple saltant)
        if (verticalSpeed <= 0.5f && BridgeContact(bodyPosition, Vector3.down, out RaycastHit hit, out WebBridge bridge))
        {
            // Si hi cau de molt amunt, no: el pont fa de llit elàstic i la rebota
            if (bridge.IsBouncy && -verticalSpeed > bridge.BounceThreshold) return false;
            normal = hit.normal;
            return true;
        }

        // Per sota, pujant (saltant o deixant anar el fil de balancejar-se)
        if (verticalSpeed > 0.5f && BridgeContact(bodyPosition, Vector3.up, out hit, out _))
        {
            normal = hit.normal;
            return true;
        }
        return false;
    }

    // Si hi ha un pont a tocar del cos en aquesta direcció (avall o amunt), lluny dels seus extrems
    private bool BridgeContact(Vector3 bodyPosition, Vector3 direction, out RaycastHit hit, out WebBridge bridge)
    {
        bridge = null;
        if (!Physics.Raycast(bodyPosition, direction, out hit, bodyRadius * 3f, climbableLayers, QueryTriggerInteraction.Ignore)) return false;
        bridge = hit.collider.GetComponent<WebBridge>();
        if (bridge == null) return false;

        // Distància del cos a la cara del pont (si el pont fa pendent, el raig vertical hi arriba de biaix)
        float facing = Vector3.Dot(hit.normal, -direction);
        if (facing < 0.3f || hit.distance * facing > bodyRadius + 0.3f) return false;

        // Al tros que toca on s'enganxa el pont (un tronc, el terra), no: és com ser al tronc o a terra.
        // Si no, en baixar del pont per un extrem cap a terra, s'hi tornaria a enganxar
        Vector3 span = bridge.EndPoint - bridge.StartPoint;
        float length = span.magnitude;
        if (length < 0.01f) return false;
        float along = Vector3.Dot(hit.point - bridge.StartPoint, span) / length;
        float margin = bodyRadius + 0.1f;
        return along > margin && along < length - margin;
    }

    private bool IsGround(Collider surface)
    {
        return surface != null && (groundLayers.value & (1 << surface.gameObject.layer)) != 0;
    }

    // Terra de caminar (capes del terra) i prou pla
    private bool IsWalkableGround(RaycastHit hit)
    {
        return IsGround(hit.collider) && hit.normal.y > walkableGroundUp;
    }

    private void StartClimbing()
    {
        isClimbing = true;
        rb.useGravity = false;
        rb.linearVelocity = Vector3.zero;
        climbStartTime = Time.time;
        ResetClimbMotion();
        AudioManager.Play("grab", 0.7f);

        if (locomotion != null) locomotion.enabled = false;
    }

    private void ResetClimbMotion()
    {
        climbVelocity = Vector3.zero;
        heldDirection = Vector3.zero;
        heldNormal = wallNormal;
        lastStepNormal = wallNormal;
    }

    private void StopClimbing()
    {
        isClimbing = false;
        rb.useGravity = true;
        ResetClimbMotion();

        // Quan l'aranya baixa de la paret, forcem que el cos real es torni a posar dret 
        Vector3 currentForward = rb.rotation * Vector3.forward;
        currentForward.y = 0;
        // Si mirava amunt o avall (per exemple, baixant d'un tronc), es queda d'esquena a la paret, mirant cap enfora
        if (currentForward.sqrMagnitude < 0.25f) currentForward = new Vector3(wallNormal.x, 0f, wallNormal.z);
        if (currentForward.sqrMagnitude < 0.0001f) currentForward = Vector3.forward;
        rb.rotation = Quaternion.LookRotation(currentForward.normalized, Vector3.up);

        if (locomotion != null) locomotion.enabled = true;
    }

    private void HandleMoveInput(Vector2 input) => moveInput = input;
    private void StartSprintClimb() => currentClimbMultiplier = sprintClimbMultiplier;
    private void StopSprintClimb() => currentClimbMultiplier = 1f;

    private void ExecuteClimbBehavior()
    {
        // Cap on vol anar el jugador sobre la superfície (amb el joystick a mitges, més a poc a poc)
        Vector2 input = Vector2.ClampMagnitude(moveInput, 1f);
        Vector3 inputDirection = SurfaceDirection(input);
        Vector3 climbDirection = inputDirection.sqrMagnitude > 0.0001f ? inputDirection.normalized : Vector3.zero;

        Quaternion targetBodyRotation;

        if (climbDirection != Vector3.zero)
        {
            // Si ens movem, el cos mira cap a on anem (climbDirection) i les potes van cap a la paret (wallNormal)
            targetBodyRotation = Quaternion.LookRotation(climbDirection, wallNormal);
        }
        else
        {
            // Si estem quiets, mantenim l'eix UP enganxat a la paret sense alterar la direcció de mirada
            targetBodyRotation = Quaternion.FromToRotation(rb.rotation * Vector3.up, wallNormal) * rb.rotation;
        }

        // Girem el Rigidbody real del personatge
        rb.MoveRotation(Quaternion.Slerp(rb.rotation, targetBodyRotation, Time.fixedDeltaTime * rotationSpeed));

        // Girem el teu mesh visual aplicant l'offset
        if (characterMesh != null)
        {
            characterMesh.localRotation = Quaternion.Slerp(characterMesh.localRotation, Quaternion.Euler(climbingRotationOffset), Time.fixedDeltaTime * rotationSpeed);
        }

        // La velocitat gira amb la superfície (en una cantonada no es perd) i arrenca i frena de manera suau
        climbVelocity = Quaternion.FromToRotation(lastStepNormal, wallNormal) * climbVelocity;
        climbVelocity = Vector3.ProjectOnPlane(climbVelocity, wallNormal);
        lastStepNormal = wallNormal;
        Vector3 targetVelocity = inputDirection * climbSpeed * currentClimbMultiplier * PlayerUpgrades.ClimbSpeedMultiplier;
        climbVelocity = Vector3.MoveTowards(climbVelocity, targetVelocity, climbAcceleration * Time.fixedDeltaTime);

        // Movem l'objecte en la direcció calculada (més ràpid si es manté Córrer)
        Vector3 movement = climbVelocity * Time.fixedDeltaTime;

        // Passes mentre escala (més seguides si corre)
        if (climbDirection != Vector3.zero)
        {
            climbStepTimer -= Time.fixedDeltaTime;
            if (climbStepTimer <= 0f)
            {
                AudioManager.Play("step", 0.4f, 0.1f);
                climbStepTimer = 0.16f / currentClimbMultiplier;
            }
        }

        // Adherència (si no hi ha cap fil enganxat, que llavors mana el fil)
        if (!IsWebAttached())
        {
            // Mentre escalem, l'aranya només es mou amb MovePosition: anul·lem qualsevol velocitat que li hagi quedat
            // (per exemple, d'un cop contra el sostre), perquè no se'n vagi separant de la superfície a poc a poc
            rb.linearVelocity = Vector3.zero;

            float maxCorrection = surfaceSnapSpeed * Time.fixedDeltaTime;
            if (hasSurfaceHit)
            {
                // La mantenim a la distància justa de la superfície: si s'allunya (superfícies corbes) l'apropem i si s'hi fica la separem
                float surfaceGap = Vector3.Dot(rb.position - surfacePoint, surfaceHitNormal);
                float correction = Mathf.Clamp(surfaceGap - (bodyRadius + surfaceSkin), -maxCorrection, maxCorrection);
                movement -= surfaceHitNormal * correction;
            }
            else
            {
                // Hem perdut la superfície un moment: ens hi apropem per tornar-la a trobar
                movement -= wallNormal * maxCorrection;
            }
        }

        rb.MovePosition(rb.position + movement);
    }

    // Cap on es mou l'aranya sobre la superfície segons el joystick (o WASD):
    //  - A les parets, endavant és cap on mira la càmera; si la càmera mira la paret de cara, amunt.
    //  - A terra i als sostres, com quan camina: endavant és allunyar-se de la càmera.
    // Mentre es manté premuda la mateixa direcció, es conserva i gira amb la superfície: en passar d'una paret a un sostre,
    // en voltar un tronc o si la càmera es mou, l'aranya continua recte en lloc de canviar de sentit
    private Vector3 SurfaceDirection(Vector2 input)
    {
        if (input.sqrMagnitude < 0.01f)
        {
            heldDirection = Vector3.zero;
            heldNormal = wallNormal;
            return Vector3.zero;
        }

        // La direcció que ja portava gira amb la superfície
        if (heldDirection != Vector3.zero)
        {
            heldDirection = Quaternion.FromToRotation(heldNormal, wallNormal) * heldDirection;
            heldDirection = Vector3.ProjectOnPlane(heldDirection, wallNormal).normalized;
        }
        heldNormal = wallNormal;

        Vector3 fresh = MapInput(input.normalized, wallNormal);
        if (fresh != Vector3.zero)
        {
            bool newInput = heldDirection == Vector3.zero || Vector2.Angle(input, heldInput) > inputChangeAngle;
            if (newInput)
            {
                heldDirection = fresh;
                heldInput = input;
            }
            else if (Vector3.Angle(heldDirection, fresh) < 100f)
            {
                // Si la càmera hi està més o menys d'acord, la direcció s'hi va acostant a poc a poc (a terra i als sostres
                // la càmera gira l'aranya, com quan camina). Si s'hi oposa (acaba de passar a un sostre), es manté
                heldDirection = Vector3.RotateTowards(heldDirection, fresh, cameraSteerSpeed * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
            }
        }

        return heldDirection * input.magnitude;
    }

    // La direcció «nova» (sense tenir en compte la que ja portava) per a una entrada i una superfície
    private Vector3 MapInput(Vector2 input, Vector3 normal)
    {
        Transform view = cam != null ? cam : transform;

        // A terra i als sostres: endavant és allunyar-se de la càmera i els costats són els de la càmera
        Vector3 cameraForward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (cameraForward.sqrMagnitude < 0.0001f) cameraForward = Vector3.ProjectOnPlane(view.up, Vector3.up);
        Vector3 floorForward = Vector3.ProjectOnPlane(cameraForward.normalized, normal);
        Vector3 floorRight = Vector3.ProjectOnPlane(view.right, normal);

        // A les parets, «on miris, hi vas»: endavant és cap on mira la càmera, al llarg de la paret. Si la càmera mira
        // la paret de cara (a menys de faceUpAngle graus), endavant és amunt; entremig, en diagonal.
        // Els costats són a la dreta i a l'esquerra d'aquesta direcció
        Vector3 wallUp = Vector3.ProjectOnPlane(Vector3.up, normal);
        Vector3 wallAlong = Vector3.ProjectOnPlane(cameraForward.normalized, normal);
        Vector3 flatNormal = new Vector3(normal.x, 0f, normal.z);
        float facing = flatNormal.sqrMagnitude > 0.0001f ? Vector3.Dot(cameraForward.normalized, -flatNormal.normalized) : 1f; // 1 = de cara
        float upAmount = Mathf.InverseLerp(Mathf.Cos(lookAlongAngle * Mathf.Deg2Rad), Mathf.Cos(faceUpAngle * Mathf.Deg2Rad), facing);
        Vector3 wallForward = Blend(wallAlong, wallUp, upAmount);
        Vector3 wallRight = wallForward != Vector3.zero ? Vector3.Cross(normal, wallForward) : Vector3.zero;

        // 1 a les parets, 0 a terra i als sostres (i una transició entre totes dues coses als pendents)
        float wallAmount = Mathf.InverseLerp(0.85f, 0.55f, Mathf.Abs(normal.y));
        Vector3 forward = Blend(floorForward, wallForward, wallAmount);
        Vector3 right = Blend(floorRight, wallRight, wallAmount);

        Vector3 direction = Vector3.ProjectOnPlane(forward * input.y + right * input.x, normal);
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.zero;
    }

    // Barreja dues direccions; si s'oposen, en tria una (barrejades s'anul·larien)
    private static Vector3 Blend(Vector3 a, Vector3 b, float t)
    {
        a = a.sqrMagnitude > 0.0001f ? a.normalized : Vector3.zero;
        b = b.sqrMagnitude > 0.0001f ? b.normalized : Vector3.zero;
        if (a == Vector3.zero) return b;
        if (b == Vector3.zero) return a;
        if (Vector3.Dot(a, b) < -0.2f) return t >= 0.5f ? b : a;
        return Vector3.Lerp(a, b, t).normalized;
    }

    private void ExecutarSaltDeParet()
    {
        // Només podem fer el salt de paret si estem escalant actualment
        if (!isClimbing) return;

        // Sortim de l'estat d'escalada immediatament
        isClimbing = false;
        ResetClimbMotion();
        if (locomotion != null) locomotion.enabled = true;

        // Evitem que l'aranya es torni a enganxar a la mateixa paret just després de saltar
        climbBlockedUntil = Time.time + cooldownTornarAEscalar;

        rb.useGravity = true;

        // Calculem la direcció de l'impuls: sempre cap enfora de la superfície i, si és una paret, també cap amunt
        // (en un sostre l'impuls cap amunt empenyeria l'aranya contra el sostre, per això es redueix fins a zero)
        float impulsAmunt = forcaSaltAmunt * Mathf.Clamp01(wallNormal.y + 1f);
        Vector3 direccioSalt = (wallNormal * forcaSaltEnrere) + (Vector3.up * impulsAmunt);

        // Apliquem la força física al Rigidbody de l'aranya
        rb.linearVelocity = Vector3.zero;
        rb.AddForce(direccioSalt, ForceMode.Impulse);
        AudioManager.Play("jump");
        if (bodyAnimator == null) bodyAnimator = GetComponent<SpiderBodyAnimator>();
        if (bodyAnimator != null) bodyAnimator.OnJump();
    }

    private void ResetMeshRotation()
    {
        if (characterMesh != null && characterMesh.localRotation != groundInitialLocalRotation)
        {
            characterMesh.localRotation = Quaternion.Slerp(characterMesh.localRotation, groundInitialLocalRotation, Time.fixedDeltaTime * rotationSpeed);
        }
    }

    void OnDestroy()
    {
        // Ens desubscrivim per evitar errors de memòria
        if (inputReader != null)
        {
            inputReader.jumpEvent -= ExecutarSaltDeParet;
            inputReader.moveEvent -= HandleMoveInput;
            inputReader.sprintStartedEvent -= StartSprintClimb;
            inputReader.sprintCanceledEvent -= StopSprintClimb;
        }
    }


}

