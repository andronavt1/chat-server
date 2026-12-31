using UnityEngine;

/// <summary>
/// Top-down orthographic camera rendered into a RenderTexture and shown
/// on a round RawImage in the HUD (wired by LeonidaSceneBuilder).
/// </summary>
public class MinimapCamera : MonoBehaviour
{
    void LateUpdate()
    {
        var player = PlayerController.Instance;
        if (!player) return;
        Vector3 focus = player.currentVehicle ? player.currentVehicle.transform.position : player.transform.position;
        transform.position = new Vector3(focus.x, 80f, focus.z);
        transform.rotation = Quaternion.Euler(90f, 0f, 0f); // north-up
    }
}
