using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Police pursuit: chases the player (or the player's car), tries to ram,
/// and flashes its light bar (VehicleController handles the flashing).
/// Spawning/despawning is managed by CityGenerator.MaintainPolice.
/// </summary>
public class PoliceAI : MonoBehaviour
{
    public static readonly List<PoliceAI> All = new List<PoliceAI>();

    public float cruise = 17f;
    public float maxChaseSpeed = 42f;

    VehicleController vehicle;
    float ramCd;

    void Awake() { vehicle = GetComponent<VehicleController>(); }
    void Start() { if (!All.Contains(this)) All.Add(this); }
    void OnDestroy() { All.Remove(this); }

    void Update()
    {
        if (!vehicle) return;
        var player = PlayerController.Instance;
        if (!player) return;

        Vector3 targetPos = player.currentVehicle ? player.currentVehicle.transform.position : player.transform.position;
        Vector3 to = targetPos - transform.position; to.y = 0f;
        float dist = to.magnitude;

        float desiredYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, desiredYaw, 70f * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        float targetSpeed = dist > 8f ? Mathf.Min(cruise, maxChaseSpeed) : Mathf.Max(4f, cruise * 0.5f);
        vehicle.speed = Mathf.Lerp(vehicle.speed, targetSpeed, Time.deltaTime * 1.6f);
        transform.position += transform.forward * (vehicle.speed * Time.deltaTime);
        transform.position = new Vector3(
            Mathf.Clamp(transform.position.x, -232f, 288f), 0f,
            Mathf.Clamp(transform.position.z, -232f, 232f));
        if (CityGenerator.Instance) transform.position = CityGenerator.Instance.CollideCircle(transform.position, 2.3f);
        vehicle.SpinWheels(vehicle.speed * Time.deltaTime);

        ramCd -= Time.deltaTime;
        if (player.currentVehicle && dist < 4.2f && ramCd <= 0f)
        {
            ramCd = 1f;
            player.currentVehicle.speed *= 0.72f;
            vehicle.speed *= 0.35f;
            var gm = GameManager.Instance;
            if (gm) { gm.DamagePlayer(3f); gm.ShowToast("💥 Полиция таранит тебя!", 1.3f); }
        }
    }
}
