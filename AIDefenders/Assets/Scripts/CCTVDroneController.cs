using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(Rigidbody))]
public class CCTVDroneController : MonoBehaviour
{
    [Header("Flight")]
    public float acceleration = 22f;
    public float brake = 18f;
    public float maxSpeed = 16f;
    public float pullBackStrength = 40f;

    [Header("Look")]
    public float mouseSensitivity = 0.12f;
    public float minPitch = -85f;
    public float maxPitch = 85f;

    [Header("Zoom")]
    public float[] zoomFovs = { 60f, 40f, 25f };

    [Header("Sfx")]
    public SfxEvent flightLoop;
    public float idleLoopPitch = 0.88f;
    public float maxLoopPitch = 1.22f;
    public float loopPitchSmooth = 6f;
    public float idleLoopVolume = 0.28f;
    public float maxLoopVolume = 0.55f;
    public float loopVolumeSmooth = 5f;

    [Header("Ground")]
    public LayerMask groundMask;
    public float hullRadius = 0.85f;
    public float skinWidth = 0.08f;
    public int maxGroundBounces = 5;

    [Header("Refs")]
    public CCTVMoveLimit moveLimit;

    WaveDirector waveDirector;
    TurretPlatformPlacer buildPlacer;
    Rigidbody body;
    Renderer[] bodyRenderers;
    Camera[] zoomCameras;
    Vector3 homePosition;
    Quaternion homeRotation;
    float yaw;
    float pitch;
    int zoomLevel;
    bool flying;
    bool buildMenuOpen;
    bool buildLookHeld;
    int buildCameraChangedFrame = -1;
    AudioSource flightSource;
    float currentPitch;
    float currentVolume;
    int floorMask;
    int solidMask;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.useGravity = false;
        body.constraints = RigidbodyConstraints.FreezeRotation;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.linearDamping = 0f;
        body.angularDamping = 0f;

        Collider hull = GetComponent<Collider>();
        if (hull != null)
            hull.isTrigger = true;
        if (hullRadius < 0.05f)
            hullRadius = 0.85f;

        bodyRenderers = GetComponents<Renderer>();
        zoomCameras = GetComponentsInChildren<Camera>(true);
        homePosition = transform.position;
        homeRotation = transform.rotation;

        Vector3 euler = transform.rotation.eulerAngles;
        yaw = euler.y;
        pitch = NormalizePitch(euler.x);
        CreateFlightSource();
        currentPitch = idleLoopPitch;
    }

    void Start()
    {
        waveDirector = FindFirstObjectByType<WaveDirector>();
        if (moveLimit == null)
            moveLimit = FindFirstObjectByType<CCTVMoveLimit>();
        if (buildPlacer == null)
            buildPlacer = FindFirstObjectByType<TurretPlatformPlacer>();

        floorMask = CombatCollision.GroundMaskOrOverride(groundMask);
        solidMask = floorMask | LayerMask.GetMask("Default", "Ignore Raycast", "Turret");
        if (moveLimit != null)
            CCTVFlightObstacles.AddMissing(gameObject.scene, moveLimit.Volume, solidMask);

        if (waveDirector != null)
        {
            waveDirector.OnWaveStarted += HandleWaveStarted;
            waveDirector.OnPrepStarted += HandlePrepStarted;
            waveDirector.OnStageComplete += HandleStageComplete;
        }

        bool inPlay = waveDirector != null &&
            (waveDirector.Phase == WavePhase.Prep || waveDirector.Phase == WavePhase.Combat);
        SetFlying(inPlay);
    }

    void OnDestroy()
    {
        SetCursorLocked(false);
        if (waveDirector == null)
            return;

        waveDirector.OnWaveStarted -= HandleWaveStarted;
        waveDirector.OnPrepStarted -= HandlePrepStarted;
        waveDirector.OnStageComplete -= HandleStageComplete;
    }

    void HandleWaveStarted(int waveIndex)
    {
        SetFlying(true);
    }

    void HandlePrepStarted(int waveIndex, float duration)
    {
        SetFlying(true);
    }

    void HandleStageComplete()
    {
        SetFlying(false);
    }

    void SetFlying(bool enabled)
    {
        flying = enabled;
        if (!body.isKinematic) body.linearVelocity = Vector3.zero;
        body.isKinematic = !enabled;

        SetVisible(enabled);
        SetCursorLocked(enabled && !buildMenuOpen);

        if (!enabled)
        {
            transform.position = homePosition;
            transform.rotation = homeRotation;
            Vector3 euler = homeRotation.eulerAngles;
            yaw = euler.y;
            pitch = NormalizePitch(euler.x);
            zoomLevel = 0;
        }

        ApplyZoom();
    }

    public void SetBuildMenuOpen(bool open)
    {
        if (buildMenuOpen == open) return;
        buildMenuOpen = open;
        buildLookHeld = false;
        buildCameraChangedFrame = Time.frameCount;
        if (flying) SetCursorLocked(!open);
    }

    void LateUpdate()
    {
        if (BattlePauseMenu.IsPaused)
            return;

        TickFlightLoop();
        if (!flying)
            return;

        if (buildPlacer == null)
            buildPlacer = FindFirstObjectByType<TurretPlatformPlacer>();

        bool menuOpen = buildPlacer != null && buildPlacer.BlocksPlayerLook;
        SetBuildMenuOpen(menuOpen);
        bool lookHeld = menuOpen && !buildPlacer.IsDragging && IsMiddleMouseHeld();
        if (buildLookHeld != lookHeld)
        {
            buildLookHeld = lookHeld;
            buildCameraChangedFrame = Time.frameCount;
        }
        SetCursorLocked(!menuOpen || lookHeld);

        if ((menuOpen && !lookHeld) || Time.frameCount == buildCameraChangedFrame)
            return;

        ReadLook(out float mouseX, out float mouseY);
        yaw += mouseX * mouseSensitivity * GameAudioSettings.LookSensitivity;
        pitch = Mathf.Clamp(pitch - mouseY * mouseSensitivity * GameAudioSettings.LookSensitivity, minPitch, maxPitch);
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

        if (!menuOpen) UpdateZoom();
    }

    static bool IsMiddleMouseHeld()
    {
#if ENABLE_INPUT_SYSTEM
        Mouse mouse = Mouse.current;
        if (mouse != null) return mouse.middleButton.isPressed;
#endif
        return Input.GetMouseButton(2);
    }

    void UpdateZoom()
    {
        float scroll = ReadScroll();
        if (scroll > 0.01f)
            zoomLevel++;
        else if (scroll < -0.01f)
            zoomLevel--;
        else
            return;

        int maxLevel = zoomFovs != null && zoomFovs.Length > 0 ? zoomFovs.Length - 1 : 0;
        zoomLevel = Mathf.Clamp(zoomLevel, 0, maxLevel);
        ApplyZoom();
    }

    void ApplyZoom()
    {
        if (zoomCameras == null || zoomCameras.Length == 0)
            return;

        float fov = 60f;
        if (zoomFovs != null && zoomFovs.Length > 0)
        {
            int index = Mathf.Clamp(zoomLevel, 0, zoomFovs.Length - 1);
            fov = zoomFovs[index];
        }

        for (int i = 0; i < zoomCameras.Length; i++)
        {
            if (zoomCameras[i] != null && !zoomCameras[i].orthographic)
                zoomCameras[i].fieldOfView = fov;
        }
    }

    void FixedUpdate()
    {
        if (!flying || body.isKinematic)
            return;

        Vector3 wish = ReadMoveWish();
        Vector3 velocity = body.linearVelocity;

        if (wish.sqrMagnitude > 0.0001f)
            velocity += wish.normalized * acceleration * GameAudioSettings.MoveSensitivity * Time.fixedDeltaTime;
        else
            velocity = Vector3.MoveTowards(velocity, Vector3.zero, brake * Time.fixedDeltaTime);

        float speedLimit = maxSpeed * GameAudioSettings.MoveSensitivity;
        if (velocity.magnitude > speedLimit)
            velocity = velocity.normalized * speedLimit;

        velocity = ConstrainToLimit(velocity);
        velocity = ConstrainToWorld(velocity, Time.fixedDeltaTime);
        body.linearVelocity = velocity;
    }

    Vector3 ReadMoveWish()
    {
        float x = 0f;
        float z = 0f;
        float y = 0f;

#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
                x += 1f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
                x -= 1f;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
                z += 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
                z -= 1f;
            if (keyboard.spaceKey.isPressed)
                y += 1f;
            if (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed)
                y -= 1f;
        }
        else
#endif
        {
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
                x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
                x -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
                z += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
                z -= 1f;
            if (Input.GetKey(KeyCode.Space))
                y += 1f;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                y -= 1f;
        }

        Vector3 planar = Quaternion.Euler(0f, yaw, 0f) * new Vector3(x, 0f, z);
        planar.y = 0f;
        Vector3 wish = planar + Vector3.up * y;
        if (wish.sqrMagnitude > 1f)
            wish.Normalize();
        return wish;
    }

    void ReadLook(out float mouseX, out float mouseY)
    {
        mouseX = 0f;
        mouseY = 0f;

#if ENABLE_INPUT_SYSTEM
        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            Vector2 delta = mouse.delta.ReadValue();
            mouseX = delta.x;
            mouseY = delta.y;
            return;
        }
#endif
        mouseX = Input.GetAxisRaw("Mouse X") * 20f;
        mouseY = Input.GetAxisRaw("Mouse Y") * 20f;
    }

    float ReadScroll()
    {
#if ENABLE_INPUT_SYSTEM
        Mouse mouse = Mouse.current;
        if (mouse != null)
            return mouse.scroll.ReadValue().y;
#endif
        return Input.mouseScrollDelta.y;
    }

    Vector3 ConstrainToLimit(Vector3 velocity)
    {
        Collider volume = moveLimit != null ? moveLimit.Volume : null;
        if (volume == null)
            return velocity;

        Vector3 pos = body.position;
        if (IsInside(volume, pos))
            return velocity;

        Vector3 closest = volume.ClosestPoint(pos);
        Vector3 inward = closest - pos;
        if (inward.sqrMagnitude < 0.000001f)
            return velocity;

        Vector3 dir = inward.normalized;
        float outward = Vector3.Dot(velocity, -dir);
        if (outward > 0f)
            velocity += dir * outward;

        velocity += dir * pullBackStrength * Time.fixedDeltaTime;
        return velocity;
    }

    Vector3 ConstrainToWorld(Vector3 velocity, float step)
    {
        PhysicsScene physics = gameObject.scene.GetPhysicsScene();
        float radius = FlightCollisionRadius();
        float skin = Mathf.Max(0.01f, skinWidth);
        Vector3 pos = body.position;
        const QueryTriggerInteraction query = QueryTriggerInteraction.Ignore;

        // Start at the hull center so this correction cannot snap through a roof overhead.
        if (physics.Raycast(pos, Vector3.down, out RaycastHit down, radius + skin, floorMask, query))
        {
            float minY = down.point.y + radius + skin;
            if (pos.y < minY)
            {
                pos.y = minY;
                body.position = pos;
                if (velocity.y < 0f)
                    velocity.y = 0f;
            }
        }

        Vector3 start = pos;
        Vector3 remaining = velocity * step;
        bool slid = false;
        int bounces = Mathf.Max(1, maxGroundBounces);
        for (int i = 0; i < bounces; i++)
        {
            float distance = remaining.magnitude;
            if (distance < 0.0001f)
                break;

            Vector3 dir = remaining / distance;
            if (physics.SphereCast(pos, radius, dir, out RaycastHit hit, distance + skin, solidMask, query))
            {
                float allowed = Mathf.Clamp(hit.distance - skin, 0f, distance);
                pos += dir * allowed;
                remaining = Vector3.ProjectOnPlane(remaining - dir * allowed, hit.normal);
                slid = true;
            }
            else
            {
                pos += remaining;
                break;
            }
        }

        Vector3 displacement = pos - start;
        float travel = displacement.magnitude;
        // The rigidbody integrates along a straight line even when the sweep slid around an edge.
        if (slid && travel > .0001f)
        {
            Vector3 direction = displacement / travel;
            if (physics.SphereCast(start, radius, direction, out RaycastHit hit, travel, solidMask, query))
                displacement = direction * Mathf.Max(0f, hit.distance - skin);
        }
        return displacement / step;
    }

    float FlightCollisionRadius()
    {
        float radius = Mathf.Max(.05f, hullRadius);
        float maxFov = 60f;
        if (zoomFovs != null)
            foreach (float fov in zoomFovs)
                maxFov = Mathf.Max(maxFov, fov);

        // Include the entire near clipping plane of each forward-mounted camera.
        foreach (Camera camera in zoomCameras)
        {
            if (camera == null) continue;
            float near = camera.nearClipPlane;
            float halfHeight = camera.orthographic ? camera.orthographicSize
                : near * Mathf.Tan(Mathf.Max(maxFov, camera.fieldOfView) * .5f * Mathf.Deg2Rad);
            float halfWidth = halfHeight * camera.aspect;
            float reach = new Vector3(halfWidth, halfHeight, near).magnitude;
            radius = Mathf.Max(radius, Vector3.Distance(transform.position, camera.transform.position) + reach);
        }
        return radius;
    }

    static bool IsInside(Collider volume, Vector3 worldPoint)
    {
        Vector3 closest = volume.ClosestPoint(worldPoint);
        return (closest - worldPoint).sqrMagnitude < 0.0001f;
    }

    static float NormalizePitch(float eulerX)
    {
        if (eulerX > 180f)
            eulerX -= 360f;
        return eulerX;
    }

    void SetVisible(bool visible)
    {
        if (bodyRenderers == null)
            return;

        for (int i = 0; i < bodyRenderers.Length; i++)
        {
            if (bodyRenderers[i] != null)
                bodyRenderers[i].enabled = visible;
        }
    }

    void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    void CreateFlightSource()
    {
        GameObject go = new GameObject("FlightLoop");
        go.transform.SetParent(transform, false);
        flightSource = go.AddComponent<AudioSource>();
        flightSource.playOnAwake = false;
        flightSource.loop = true;
        flightSource.spatialBlend = 0f;
        flightSource.dopplerLevel = 0f;
        flightSource.priority = 64;
        flightSource.volume = 0f;
        flightSource.pitch = idleLoopPitch;
    }

    void TickFlightLoop()
    {
        if (flightSource == null)
            return;

        AudioClip clip = flightLoop != null ? flightLoop.FirstClip() : null;
        if (clip == null)
        {
            if (flightSource.isPlaying)
                flightSource.Stop();
            currentVolume = 0f;
            return;
        }

        if (flightSource.clip != clip)
            flightSource.clip = clip;

        float speed = body != null && flying ? body.linearVelocity.magnitude : 0f;
        float t = maxSpeed > 0.01f ? Mathf.Clamp01(speed / maxSpeed) : 0f;
        float targetPitch = Mathf.Lerp(idleLoopPitch, maxLoopPitch, t);
        float eventVolume = flightLoop != null ? flightLoop.volume : 1f;
        float targetVolume = flying
            ? Mathf.Lerp(idleLoopVolume, maxLoopVolume, t) * eventVolume
            : 0f;

        currentPitch = Mathf.MoveTowards(currentPitch, targetPitch, loopPitchSmooth * Time.deltaTime);
        currentVolume = Mathf.MoveTowards(currentVolume, targetVolume, loopVolumeSmooth * Time.deltaTime);
        flightSource.pitch = currentPitch;
        flightSource.volume = currentVolume;

        if (currentVolume > 0.001f)
        {
            if (!flightSource.isPlaying)
                flightSource.Play();
        }
        else if (flightSource.isPlaying)
        {
            flightSource.Stop();
        }
    }
}
