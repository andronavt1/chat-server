using UnityEngine;

/// <summary>
/// Civilian traffic: drives a rectangular loop around a city block
/// (points set by CityGenerator), brakes for cars/peds ahead.
/// Disabled while the player is stealing/driving this car.
/// </summary>
public class TrafficAI : MonoBehaviour
{
    public Vector3[] loop;
    public int waypoint;
    public float cruise = 11f;

    VehicleController vehicle;

    void Awake() { vehicle = GetComponent<VehicleController>(); }

    void Update()
    {
        if (!vehicle || loop == null || loop.Length == 0) return;
        var player = PlayerController.Instance;
        if (player && player.currentVehicle == vehicle) return;

        Vector3 target = loop[waypoint];
        Vector3 to = target - transform.position; to.y = 0f;
        if (to.magnitude < 4f) { waypoint = (waypoint + 1) % loop.Length; return; }

        float desiredYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, desiredYaw, 55f * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        // brake for anything ahead
        float targetSpeed = cruise;
        Vector3 fwd = transform.forward;
        foreach (var other in VehicleController.All)
        {
            if (!other || other == vehicle) continue;
            Vector3 rel = other.transform.position - transform.position; rel.y = 0f;
            if (rel.magnitude < 8f && Vector3.Dot(rel.normalized, fwd) > 0.75f)
                targetSpeed = Mathf.Min(targetSpeed, Mathf.Abs(other.speed));
        }
        foreach (var p in PedestrianAI.All)
        {
            if (!p || p.state == PedestrianAI.State.Down) continue;
            Vector3 rel = p.transform.position - transform.position; rel.y = 0f;
            if (rel.magnitude < 6f && rel.sqrMagnitude > 0.01f && Vector3.Dot(rel.normalized, fwd) > 0.7f)
                targetSpeed = 0f;
        }

        vehicle.speed = Mathf.Lerp(vehicle.speed, targetSpeed, Time.deltaTime * 2f);
        transform.position += fwd * (vehicle.speed * Time.deltaTime);
        transform.position = new Vector3(
            Mathf.Clamp(transform.position.x, -232f, 288f), 0f,
            Mathf.Clamp(transform.position.z, -232f, 232f));
        if (CityGenerator.Instance) transform.position = CityGenerator.Instance.CollideCircle(transform.position, 2.3f);
        vehicle.SpinWheels(vehicle.speed * Time.deltaTime);

        // traffic can also hit pedestrians (no crime for the player)
        if (Mathf.Abs(vehicle.speed) > 4f)
        {
            foreach (var p in PedestrianAI.All)
            {
                if (!p || p.state == PedestrianAI.State.Down) continue;
                if (Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z),
                                     new Vector2(transform.position.x, transform.position.z)) < 2f)
                    p.Down();
            }
        }
    }

    /// <summary>After being stolen and abandoned, head for the nearest loop point.</summary>
    public void ResumeFromCurrent()
    {
        if (loop == null || loop.Length == 0) return;
        float best = float.MaxValue; int bestI = 0;
        for (int i = 0; i < loop.Length; i++)
        {
            float d = Vector3.Distance(transform.position, loop[i]);
            if (d < best) { best = d; bestI = i; }
        }
        waypoint = (bestI + 1) % loop.Length;
        vehicle.speed = Mathf.Max(vehicle.speed, cruise * 0.5f);
    }
}
