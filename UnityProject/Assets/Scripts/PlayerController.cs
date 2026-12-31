using UnityEngine;

/// <summary>
/// Third-person player: WASD movement (camera-relative), SHIFT run,
/// SPACE jump, F/E enter-exit vehicle, LMB shoot. Procedural limb swing.
/// </summary>
public class PlayerController : MonoBehaviour
{
    public static PlayerController Instance;

    public float walkSpeed = 4.6f;
    public float runSpeed = 9.5f;
    public float jumpForce = 7.2f;
    public float gravity = 22f;

    public VehicleController currentVehicle;
    public VehicleController nearestVehicle;

    // Procedural body parts (wired by CityGenerator)
    public Transform legL, legR, armL, armR;

    CharacterController cc;
    float vy;
    bool grounded = true;
    float phase;
    float shootCd;

    void Awake() { Instance = this; cc = GetComponent<CharacterController>(); }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.E)) ToggleVehicle();
        if (currentVehicle)
        {
            // ride along with the car so enemies/minimap can target us
            transform.position = currentVehicle.transform.position;
            return;
        }

        grounded = cc.isGrounded;
        if (grounded && vy < 0f) vy = -1f;
        if (Input.GetKeyDown(KeyCode.Space) && grounded) { vy = jumpForce; grounded = false; }

        // camera-relative movement
        var cam = Camera.main;
        Vector3 fwd = cam ? cam.transform.forward : Vector3.forward; fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized; // Unity: up x fwd = right

        float ix = Input.GetAxisRaw("Horizontal");
        float iz = Input.GetAxisRaw("Vertical");
        Vector3 move = fwd * iz + right * ix;
        bool moving = move.sqrMagnitude > 0.001f;
        float speed = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? runSpeed : walkSpeed;

        if (moving)
        {
            move.Normalize();
            float targetYaw = Mathf.Atan2(move.x, move.z) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, Mathf.MoveTowardsAngle(transform.eulerAngles.y, targetYaw, 720f * Time.deltaTime), 0f);
            phase += Time.deltaTime * (speed > 6f ? 13f : 9f);
        }

        vy -= gravity * Time.deltaTime;
        Vector3 vel = move.normalized * (moving ? speed : 0f);
        vel.y = vy;
        if (cc) cc.Move(vel * Time.deltaTime);
        else transform.position += vel * Time.deltaTime;

        AnimateLimbs(moving, speed);

        if (Input.GetMouseButtonDown(0)) Shoot();

        // nearest enterable car
        nearestVehicle = null;
        float best = 4.2f;
        foreach (var v in VehicleController.All)
        {
            if (!v || v.isPolice) continue;
            float d = Vector2.Distance(new Vector2(v.transform.position.x, v.transform.position.z),
                                       new Vector2(transform.position.x, transform.position.z));
            if (d < best) { best = d; nearestVehicle = v; }
        }
    }

    void AnimateLimbs(bool moving, float speed)
    {
        float swing = moving ? Mathf.Sin(phase) * 0.75f : 0f;
        if (legL) legL.localRotation = Quaternion.Euler(swing * Mathf.Rad2Deg, 0f, 0f);
        if (legR) legR.localRotation = Quaternion.Euler(-swing * Mathf.Rad2Deg, 0f, 0f);
        if (armL) armL.localRotation = Quaternion.Euler(-swing * 0.85f * Mathf.Rad2Deg, 0f, 0f);
        if (armR) armR.localRotation = Quaternion.Euler(swing * 0.85f * Mathf.Rad2Deg, 0f, 0f);
        if (!grounded && cc)
        {
            if (armL) armL.localRotation = Quaternion.Euler(-140f, 0f, 0f);
            if (armR) armR.localRotation = Quaternion.Euler(-140f, 0f, 0f);
        }
    }

    public void ToggleVehicle()
    {
        var gm = GameManager.Instance;
        if (currentVehicle)
        {
            ExitVehicle();
            if (gm) gm.ShowToast("🚶 Ты вышел из машины", 1.4f);
            return;
        }
        if (!nearestVehicle)
        {
            if (gm) gm.ShowToast("🚶 Подойди к машине и нажми F", 1.4f);
            return;
        }
        var car = nearestVehicle;
        currentVehicle = car;
        car.speed = Mathf.Max(car.speed, 0f);
        var traffic = car.GetComponent<TrafficAI>();
        if (traffic && traffic.enabled)
        {
            traffic.enabled = false;
            car.wasTraffic = true;
            if (gm) { gm.AddCrime(25f, true); gm.ShowToast("🚗 УГОН! Владелец в шоке…", 2.2f); }
        }
        else if (gm) gm.ShowToast("🚗 Двигатель ревёт! WASD — ехать, Shift — нитро, Space — ручник", 2.4f);
        gameObject.SetActive(true); // keep visible=false handled per-renderer below
        SetPlayerVisible(false);
        if (cc) cc.enabled = false;
        if (MissionManager.Instance) MissionManager.Instance.OnPlayerEnteredCar();
    }

    public void ExitVehicle()
    {
        var car = currentVehicle;
        if (!car) return;
        currentVehicle = null;
        Vector3 side = car.transform.right * 2.4f; // exit on the car's right side
        Vector3 exitPos = car.transform.position + side;
        exitPos.y = 0f;
        if (CityGenerator.Instance) exitPos = CityGenerator.Instance.CollideCircle(exitPos, 0.7f);
        transform.position = exitPos;
        SetPlayerVisible(true);
        if (cc) cc.enabled = true;
        car.speed *= 0.25f;
        if (car.wasTraffic)
        {
            var traffic = car.GetComponent<TrafficAI>();
            if (traffic) { traffic.enabled = true; traffic.ResumeFromCurrent(); }
        }
    }

    public void ForceExitVehicleSilent()
    {
        if (!currentVehicle) return;
        var car = currentVehicle;
        currentVehicle = null;
        car.speed = 0f;
        SetPlayerVisible(true);
        if (cc) cc.enabled = true;
    }

    void SetPlayerVisible(bool visible)
    {
        foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = visible;
    }

    public void Shoot()
    {
        if (currentVehicle) return;
        var gm = GameManager.Instance;
        if (gm && gm.elapsed < shootCd) return;
        if (gm) shootCd = gm.elapsed + 0.18f;

        var cam = Camera.main;
        Vector3 dir = cam ? cam.transform.forward : transform.forward;
        dir.y = 0f; dir.Normalize();
        transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, 0f);

        // simple tracer (thin stretched box, removed after 70ms)
        var tracer = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tracer.name = "Tracer";
        tracer.transform.position = transform.position + Vector3.up * 1.5f + dir * 22f;
        tracer.transform.rotation = Quaternion.LookRotation(dir);
        tracer.transform.localScale = new Vector3(0.05f, 0.05f, 44f);
        var col = tracer.GetComponent<Collider>(); if (col) Destroy(col);
        var mat = tracer.GetComponent<Renderer>().material;
        mat.color = new Color(1f, 0.95f, 0.6f);
        Destroy(tracer, 0.07f);

        PedestrianAI bestPed = null; VehicleController bestCar = null; float bestD = 42f;
        foreach (var p in PedestrianAI.All)
        {
            if (!p || p.state == PedestrianAI.State.Down) continue;
            Vector3 to = p.transform.position - transform.position; to.y = 0f;
            float d = to.magnitude;
            if (d < 1f || d > 42f) continue;
            if (Vector3.Angle(to.normalized, dir) < 10f && d < bestD) { bestD = d; bestPed = p; bestCar = null; }
        }
        foreach (var v in VehicleController.All)
        {
            if (!v) continue;
            Vector3 to = v.transform.position - transform.position; to.y = 0f;
            float d = to.magnitude;
            if (d < 1f || d > 42f) continue;
            if (Vector3.Angle(to.normalized, dir) < 9f && d < bestD) { bestD = d; bestCar = v; bestPed = null; }
        }

        if (bestPed)
        {
            bestPed.Down();
            if (gm) { gm.AddCrime(60f); gm.ShowToast("🚔 Свидетель вызвал полицию!", 1.8f); }
        }
        else if (bestCar)
        {
            bestCar.TakeDamage(18f);
            if (gm) gm.ShowToast("🔫 Машина повреждена", 0.9f);
        }
        foreach (var p in PedestrianAI.All)
            if (p && p.state == PedestrianAI.State.Walk &&
                Vector3.Distance(p.transform.position, transform.position) < 18f)
                p.FleeFrom(transform.position);
    }
}
