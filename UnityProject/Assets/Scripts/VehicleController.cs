using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Arcade car: model forward is +Z (Unity convention).
/// When occupied by the player: WASD drive, SHIFT nitro, SPACE handbrake.
/// TrafficAI / PoliceAI drive the same <see cref="speed"/> field when free.
/// Car-vs-car pushing lives in GameManager.UpdateCarCollisions.
/// </summary>
public class VehicleController : MonoBehaviour
{
    public static readonly List<VehicleController> All = new List<VehicleController>();

    public bool isPolice;
    public bool isParked;
    public bool wasTraffic;
    public float maxSpeed = 34f;
    public float health = 100f;
    public float speed;
    public float bumpCd;

    public Transform[] wheelPivots;
    public ParticleSystem smoke;
    public MeshRenderer redLightBar;
    public MeshRenderer blueLightBar;

    void Start()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDestroy() { All.Remove(this); }

    void Update()
    {
        var player = PlayerController.Instance;
        bool occupied = player && player.currentVehicle == this;
        if (isPolice) FlashLights();

        if (occupied) DriveByPlayer(Time.deltaTime);

        // smoke when damaged
        if (smoke)
        {
            bool smoking = health < 45f;
            if (smoking && !smoke.isPlaying) smoke.Play();
            if (!smoking && smoke.isPlaying) smoke.Stop();
        }
        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }

    void DriveByPlayer(float dt)
    {
        float fwdInput = Input.GetAxisRaw("Vertical");           // W/S or arrows
        float steer = Input.GetAxisRaw("Horizontal");            // A/D
        bool nitro = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && speed > 1f;
        bool handbrake = Input.GetKey(KeyCode.Space);

        if (fwdInput > 0f) speed += 22f * dt * (nitro ? 1.7f : 1f);
        else if (fwdInput < 0f) speed -= 26f * dt;
        else speed -= speed * dt * 0.55f;
        if (handbrake) speed -= speed * dt * 2.2f;

        float maxF = maxSpeed * (nitro ? 1.45f : 1f);
        speed = Mathf.Clamp(speed, -11f, maxF);
        if (Mathf.Abs(speed) < 0.06f && Mathf.Abs(fwdInput) < 0.01f) speed = 0f;

        float speedFactor = Mathf.Clamp(Mathf.Abs(speed) / 5f, 0f, 1f) * (speed < 0f ? -1f : 1f);
        float turnRate = (handbrake ? 55f : 38f) / (1f + Mathf.Abs(speed) * 0.012f);
        // D (steer +1) turns right: in Unity rotating +Y turns +Z toward +X (right)
        transform.Rotate(0f, steer * turnRate * dt * speedFactor, 0f);

        Vector3 prevPos = transform.position;
        transform.position += transform.forward * (speed * dt);
        transform.position = new Vector3(
            Mathf.Clamp(transform.position.x, -232f, 288f), 0f,
            Mathf.Clamp(transform.position.z, -232f, 232f));

        if (CityGenerator.Instance)
        {
            Vector3 corrected = CityGenerator.Instance.CollideCircle(transform.position, 2.3f);
            float pushed = Vector3.Distance(new Vector2(prevPos.x, prevPos.z), new Vector2(corrected.x, corrected.z));
            transform.position = corrected;
            float travelled = speed * dt;
            if (pushed > 1.2f && Mathf.Abs(travelled) > 0.01f)
            {
                float impact = Mathf.Abs(speed);
                if (impact > 9f)
                {
                    var gm = GameManager.Instance;
                    if (gm) { gm.DamagePlayer(Mathf.Clamp((impact - 8f) * 0.55f, 0f, 20f)); gm.ShowToast("💥 Авария!", 1.2f); if (impact > 14f) gm.AddCrime(18f, true); }
                    TakeDamage(impact * 1.6f);
                }
                speed *= -0.22f;
            }
        }
        SpinWheels(speed * dt);

        // run over / scare pedestrians
        foreach (var p in PedestrianAI.All)
        {
            if (!p || p.state == PedestrianAI.State.Down) continue;
            float d = Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z),
                                       new Vector2(transform.position.x, transform.position.z));
            if (d < 2.1f && Mathf.Abs(speed) > 3f)
            {
                p.Down();
                var gm = GameManager.Instance;
                if (gm) { gm.AddCrime(45f); gm.ShowToast("😱 Ты сбил пешехода!", 1.8f); }
                TakeDamage(4f); speed *= 0.82f;
                if (gm) gm.DamagePlayer(2f);
            }
            else if (Mathf.Abs(speed) > 6f && d < 7f) p.FleeFrom(transform.position);
        }
    }

    public void SpinWheels(float dist)
    {
        if (wheelPivots == null) return;
        float deg = dist * Mathf.Rad2Deg / 0.4f;
        foreach (var w in wheelPivots) if (w) w.Rotate(Vector3.right, deg, Space.Self);
    }

    public void TakeDamage(float amount)
    {
        health = Mathf.Clamp(health - amount, 0f, 100f);
    }

    void FlashLights()
    {
        float t = GameManager.Instance ? GameManager.Instance.elapsed : Time.time;
        bool on = Mathf.Sin(t * 11f) > 0f;
        if (redLightBar) SetEmissive(redLightBar, on ? 4f : 0.25f);
        if (blueLightBar) SetEmissive(blueLightBar, on ? 0.25f : 4f);
    }

    static void SetEmissive(MeshRenderer r, float intensity)
    {
        if (!r.material.HasProperty("_EmissionColor")) return;
        Color c = r.material.color;
        r.material.SetColor("_EmissionColor", c * intensity);
    }
}
