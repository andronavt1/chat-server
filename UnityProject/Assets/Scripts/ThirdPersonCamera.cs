using UnityEngine;

/// <summary>
/// Orbit follow camera. Hold RIGHT mouse button and move mouse to orbit,
/// wheel zooms. While driving it slowly settles behind the car.
/// </summary>
public class ThirdPersonCamera : MonoBehaviour
{
    public static float yaw = 2.8f;
    public static float pitch = 0.38f;
    public float distance = 8f;

    Vector3 smoothedPos;

    void Start()
    {
        var p = PlayerController.Instance;
        smoothedPos = transform.position;
    }

    void LateUpdate()
    {
        var player = PlayerController.Instance;
        if (!player) return;

        if (Input.GetMouseButton(1) || Cursor.lockState == CursorLockMode.Locked)
        {
            yaw += Input.GetAxis("Mouse X") * 0.12f;
            pitch = Mathf.Clamp(pitch + Input.GetAxis("Mouse Y") * 0.08f, -0.12f, 1.15f);
        }
        float wheel = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(wheel) > 0.01f) distance = Mathf.Clamp(distance - wheel * 6f, 4.5f, 18f);

        Vector3 target = player.currentVehicle
            ? player.currentVehicle.transform.position + Vector3.up * 1.6f
            : player.transform.position + Vector3.up * 1.7f;

        // auto-align behind car when the mouse is idle
        if (player.currentVehicle && !Input.GetMouseButton(1) && Cursor.lockState != CursorLockMode.Locked)
        {
            Vector3 f = player.currentVehicle.transform.forward;
            float desiredYaw = Mathf.Atan2(-f.x, -f.z); // radians, same space as yaw
            float diff = desiredYaw - yaw;
            while (diff > Mathf.PI) diff -= Mathf.PI * 2f;
            while (diff < -Mathf.PI) diff += Mathf.PI * 2f;
            yaw += diff * Mathf.Min(1f, Time.deltaTime * 1.4f);
            pitch = Mathf.Lerp(pitch, 0.22f, Time.deltaTime * 1.2f);
        }

        float dist = player.currentVehicle ? 11f : distance;
        float cp = Mathf.Cos(pitch), sp = Mathf.Sin(pitch);
        Vector3 desired = target + new Vector3(Mathf.Sin(yaw) * cp * dist, sp * dist, Mathf.Cos(yaw) * cp * dist);
        desired.y = Mathf.Max(desired.y, 0.7f);
        if (CityGenerator.Instance) desired = CityGenerator.Instance.CollideCircle(desired, 0.6f);

        float t = player.currentVehicle ? 1f - Mathf.Pow(0.0001f, Time.deltaTime)
                                        : 1f - Mathf.Pow(0.00001f, Time.deltaTime);
        smoothedPos = Vector3.Lerp(smoothedPos, desired, Mathf.Clamp01(t));
        transform.position = smoothedPos;
        transform.LookAt(target + Vector3.up * 0.3f);

        var cam = GetComponent<Camera>();
        if (cam)
        {
            float targetFov = player.currentVehicle && Mathf.Abs(player.currentVehicle.speed) > 26f ? 72f : 62f;
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, targetFov, Time.deltaTime * 3f);
        }
    }
}
