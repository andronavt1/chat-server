using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Leonida 6 (fan prototype) — central game state: money, wanted stars,
/// health, busted meter, toasts, police upkeep and car-vs-car collisions.
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance;

    [Header("State")]
    public int money = 250;
    public float heat = 0f;          // 0..500, stars = ceil(heat/100)
    public float health = 100f;
    public float busted = 0f;        // 0..1
    public float elapsed = 0f;
    public float lastCrimeTime = -99f;
    public int missionsDone = 0;

    [Header("HUD (assigned by LeonidaSceneBuilder)")]
    public Text moneyText;
    public Text starsText;
    public Text missionText;
    public Text missionSubText;
    public Text missionTimerText;
    public Text toastText;
    public Text hintText;
    public Image healthBar;
    public Image bustedBar;
    public GameObject bustedGroup;
    public Text bigTitleText;
    public Text bigSubText;
    public GameObject bigMessagePanel;

    private float toastTimer = 0f;
    private float policeTimer = 0f;
    private bool ending = false;

    public int Stars => heat <= 0f ? 0 : Mathf.Min(5, Mathf.CeilToInt(heat / 100f));

    void Awake()
    {
        Instance = this;
        if (bigMessagePanel) bigMessagePanel.SetActive(false);
    }

    void Update()
    {
        elapsed += Time.deltaTime;

        // wanted decay when lying low
        if (elapsed - lastCrimeTime > 16f && heat > 0f)
            heat = Mathf.Clamp(heat - Time.deltaTime * 4.5f, 0f, 500f);

        // slow health regen
        if (health > 0f && health < 100f) health = Mathf.Min(100f, health + Time.deltaTime * 1.1f);

        UpdatePolice(dt: Time.deltaTime);
        UpdateBusted(Time.deltaTime);
        UpdateCarCollisions(Time.deltaTime);
        RefreshHud();

        if (toastTimer > 0f)
        {
            toastTimer -= Time.deltaTime;
            if (toastTimer <= 0f && toastText) toastText.text = "";
        }
    }

    void RefreshHud()
    {
        if (moneyText) moneyText.text = "$" + money.ToString("N0");
        if (starsText)
        {
            var s = "";
            for (int i = 1; i <= 5; i++) s += i <= Stars ? "★" : "☆";
            starsText.text = s;
        }
        if (healthBar) healthBar.fillAmount = Mathf.Clamp01(health / 100f);
        float b = Mathf.Clamp01(busted);
        if (bustedGroup) bustedGroup.SetActive(b > 0.02f);
        if (bustedBar) bustedBar.fillAmount = b;
    }

    public void ShowToast(string msg, float seconds = 2.6f)
    {
        if (!toastText) return;
        toastText.text = msg;
        toastTimer = seconds;
    }

    public void AddMoney(int amount)
    {
        money = Mathf.Max(0, money + amount);
    }

    public void AddCrime(float amount, bool quiet = false)
    {
        heat = Mathf.Clamp(heat + amount, 0f, 500f);
        lastCrimeTime = elapsed;
        if (!quiet && amount >= 40f) ShowToast("★ ЗВЕЗДА РОЗЫСКА! Полиция уже едет…");
    }

    public void DamagePlayer(float amount)
    {
        if (ending) return;
        health -= amount;
        if (health <= 0f) { health = 0f; BigEnd("WASTED", "Ты попал в больницу. −$200 на лечение."); }
    }

    public void BigEnd(string title, string sub)
    {
        if (ending) return;
        ending = true;
        AddMoney(title == "WASTED" ? -200 : -500);
        if (bigTitleText) bigTitleText.text = title;
        if (bigSubText) bigSubText.text = sub;
        if (bigMessagePanel) bigMessagePanel.SetActive(true);
        StartCoroutine(RespawnAfterDelay());
    }

    IEnumerator RespawnAfterDelay()
    {
        yield return new WaitForSeconds(3.2f);
        if (bigMessagePanel) bigMessagePanel.SetActive(false);
        health = 100f; heat = 0f; busted = 0f; ending = false;

        if (CityGenerator.Instance) CityGenerator.Instance.ClearPolice();
        if (PlayerController.Instance)
        {
            var p = PlayerController.Instance;
            p.ForceExitVehicleSilent();
            var pcc = p.GetComponent<CharacterController>();
            if (pcc) pcc.enabled = false;
            p.transform.position = new Vector3(6f, 0f, 24f);
            if (pcc) pcc.enabled = true;
            p.transform.rotation = Quaternion.identity;
        }
        if (MissionManager.Instance) MissionManager.Instance.ResetToNeedCar();
        ShowToast("🌴 Новый день в Леониде. Удачи!");
    }

    void UpdatePolice(float dt)
    {
        policeTimer -= dt;
        if (policeTimer > 0f) return;
        policeTimer = 1.2f;
        if (CityGenerator.Instance) CityGenerator.Instance.MaintainPolice(Stars);
    }

    void UpdateBusted(float dt)
    {
        var player = PlayerController.Instance;
        if (!player || ending) return;
        float nearest = float.MaxValue;
        var targetPos = player.transform.position;
        foreach (var police in PoliceAI.All)
        {
            if (!police) continue;
            float d = Vector3.Distance(new Vector2(police.transform.position.x, police.transform.position.z),
                                       new Vector2(targetPos.x, targetPos.z));
            nearest = Mathf.Min(nearest, d);
        }
        bool slow = !player.currentVehicle || Mathf.Abs(player.currentVehicle.speed) < 2.5f;
        if (nearest < 4.5f && slow && Stars > 0)
        {
            busted = Mathf.Clamp01(busted + dt * (player.currentVehicle ? 0.5f : 0.38f));
            if (busted >= 1f) { busted = 0f; BigEnd("BUSTED", "Полиция повязала тебя. Штраф −$500."); }
        }
        else busted = Mathf.Clamp01(busted - dt * 0.5f);
    }

    /// <summary>Simple circle collisions between every pair of cars (like the web prototype).</summary>
    void UpdateCarCollisions(float dt)
    {
        var list = VehicleController.All;
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i]; if (!a) continue;
            a.bumpCd = Mathf.Max(0f, a.bumpCd - dt);
            for (int j = i + 1; j < list.Count; j++)
            {
                var b = list[j]; if (!b) continue;
                Vector3 delta = b.transform.position - a.transform.position; delta.y = 0f;
                float d = delta.magnitude;
                if (d >= 4.2f || d < 0.001f) continue;
                delta.Normalize();
                float push = (4.2f - d) / 2f;
                var player = PlayerController.Instance;
                bool aIsPlayers = player && player.currentVehicle == a;
                bool bIsPlayers = player && player.currentVehicle == b;
                bool aMovable = !aIsPlayers && !a.isParked;
                bool bMovable = !bIsPlayers && !b.isParked;
                if (aMovable && bMovable) { a.transform.position -= delta * push; b.transform.position += delta * push; }
                else if (aMovable) a.transform.position -= delta * push * 2f;
                else if (bMovable) b.transform.position += delta * push * 2f;

                float impact = Mathf.Max(Mathf.Abs(a.speed), Mathf.Abs(b.speed));
                if (a.bumpCd <= 0f && b.bumpCd <= 0f && impact > 4f)
                {
                    a.bumpCd = 0.7f; b.bumpCd = 0.7f;
                    a.speed *= 0.55f; b.speed *= 0.55f;
                    a.TakeDamage(impact * 1.1f); b.TakeDamage(impact * 1.1f);
                    if (aIsPlayers || bIsPlayers)
                    {
                        if (impact > 9f) { DamagePlayer((impact - 8f) * 0.5f); AddCrime(15f, true); ShowToast("💥 Столкновение!", 1.1f); }
                        else ShowToast("⚠ Вмятина…", 0.8f);
                    }
                }
            }
        }
        list.RemoveAll(v => !v);
    }
}
