using System.Collections;
using UnityEngine;

/// <summary>Glowing cash stash: drive/walk over it for +$100, respawns elsewhere later.</summary>
public class CashPickup : MonoBehaviour
{
    bool taken;

    void Update()
    {
        if (taken) return;
        transform.Rotate(0f, 140f * Time.deltaTime, 0f);
        transform.position = new Vector3(transform.position.x,
            1f + Mathf.Sin(Time.time * 3f + transform.position.x) * 0.18f, transform.position.z);

        var player = PlayerController.Instance;
        if (!player) return;
        Vector3 focus = player.currentVehicle ? player.currentVehicle.transform.position : player.transform.position;
        float radius = player.currentVehicle ? 3.4f : 2f;
        if (Vector2.Distance(new Vector2(transform.position.x, transform.position.z),
                             new Vector2(focus.x, focus.z)) < radius)
        {
            taken = true;
            gameObject.SetActive(false);
            var gm = GameManager.Instance;
            if (gm) { gm.AddMoney(100); gm.ShowToast("💵 Найден тайник: +$100", 1.6f); }
            StartCoroutine(RespawnLater());
        }
    }

    IEnumerator RespawnLater()
    {
        yield return new WaitForSeconds(45f);
        if (CityGenerator.Instance)
        {
            Vector3 p = CityGenerator.Instance.RandomMissionPoint();
            transform.position = new Vector3(p.x, 1f, p.z);
        }
        taken = false;
        gameObject.SetActive(true);
    }
}
