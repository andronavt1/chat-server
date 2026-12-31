using UnityEngine;

/// <summary>
/// Delivery missions: get into a car → drive to the yellow marker → pick up
/// the package → deliver it to the next marker before the timer runs out.
/// </summary>
public class MissionManager : MonoBehaviour
{
    public static MissionManager Instance;

    enum Stage { NeedCar, GetPickup, Deliver }

    public Vector3 targetPoint;
    public int reward;
    public int missionsCompleted;

    Stage stage = Stage.NeedCar;
    float timer;

    Transform marker;      // beacon group
    Transform markerBox;
    Transform packageMesh;
    Material beaconMat;

    bool built;

    void Awake()
    {
        Instance = this;
        if (!Application.isPlaying) return;
        BuildMarkerAndPackage();
        built = true;
    }

    void Start()
    {
        if (!built) { BuildMarkerAndPackage(); built = true; }
        SetNewTarget();
        marker.gameObject.SetActive(false);
    }

    void BuildMarkerAndPackage()
    {
        marker = new GameObject("MissionMarker").transform;
        marker.SetParent(transform);

        var beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        beacon.name = "Beacon";
        beacon.transform.SetParent(marker);
        beacon.transform.localPosition = new Vector3(0f, 7f, 0f);
        beacon.transform.localScale = new Vector3(4.4f, 14f, 4.4f);
        var bc = beacon.GetComponent<Collider>(); if (bc) Destroy(bc);
        beaconMat = new Material(Shader.Find("Standard"));
        beaconMat.color = new Color(1f, 0.82f, 0.25f, 0.28f);
        beaconMat.SetFloat("_Mode", 3f); // transparent
        beaconMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        beaconMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        beaconMat.EnableKeyword("_ALPHABLEND_ON");
        beaconMat.renderQueue = 3000;
        beaconMat.SetColor("_EmissionColor", new Color(1f, 0.82f, 0.25f) * 1.5f);
        beacon.GetComponent<Renderer>().material = beaconMat;

        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "Ring";
        ring.transform.SetParent(marker);
        ring.transform.localPosition = new Vector3(0f, 0.12f, 0f);
        ring.transform.localScale = new Vector3(4.6f, 0.18f, 4.6f);
        var rc = ring.GetComponent<Collider>(); if (rc) Destroy(rc);
        var ringMat = new Material(Shader.Find("Standard"));
        ringMat.color = new Color(1f, 0.82f, 0.25f); ringMat.SetColor("_EmissionColor", new Color(1f, 0.82f, 0.25f) * 2f);
        ring.GetComponent<Renderer>().material = ringMat;

        markerBox = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        markerBox.name = "MarkerBox";
        markerBox.SetParent(marker);
        markerBox.localPosition = new Vector3(0f, 1f, 0f);
        markerBox.localScale = new Vector3(0.8f, 0.6f, 0.8f);
        var mc = markerBox.GetComponent<Collider>(); if (mc) Destroy(mc);
        markerBox.GetComponent<Renderer>().material = new Material(Shader.Find("Standard")) { color = new Color(0.69f, 0.54f, 0.29f) };

        packageMesh = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        packageMesh.name = "Package";
        packageMesh.SetParent(transform);
        packageMesh.localScale = new Vector3(0.55f, 0.4f, 0.55f);
        var pc = packageMesh.GetComponent<Collider>(); if (pc) Destroy(pc);
        packageMesh.GetComponent<Renderer>().material = new Material(Shader.Find("Standard")) { color = new Color(0.69f, 0.54f, 0.29f) };
        packageMesh.gameObject.SetActive(false);
    }

    void SetNewTarget()
    {
        targetPoint = CityGenerator.Instance ? CityGenerator.Instance.RandomMissionPoint() : Vector3.zero;
        if (marker) marker.position = targetPoint;
    }

    public void OnPlayerEnteredCar()
    {
        if (stage == Stage.NeedCar)
        {
            stage = Stage.GetPickup;
            timer = 90f;
            SetNewTarget();
        }
    }

    public void ResetToNeedCar()
    {
        stage = Stage.NeedCar;
        if (packageMesh) packageMesh.gameObject.SetActive(false);
        if (marker) marker.gameObject.SetActive(false);
    }

    void FailMission(string why)
    {
        var gm = GameManager.Instance;
        if (gm) gm.ShowToast("⏰ " + why + " Новое задание ждёт.", 2.6f);
        if (packageMesh) packageMesh.gameObject.SetActive(false);
        stage = Stage.GetPickup;
        timer = 90f;
        SetNewTarget();
    }

    void Update()
    {
        var gm = GameManager.Instance;
        var player = PlayerController.Instance;
        if (!player) return;

        string mainText = "", subText = "", timerText = "";
        Vector3 focus = player.currentVehicle ? player.currentVehicle.transform.position : player.transform.position;
        float dist = Vector2.Distance(new Vector2(focus.x, focus.z), new Vector2(targetPoint.x, targetPoint.z));

        switch (stage)
        {
            case Stage.NeedCar:
                mainText = "Садись в машину!";
                subText = player.nearestVehicle ? "Нажми F — сесть за руль" : "Подойди к любому авто и нажми F";
                if (marker) marker.gameObject.SetActive(false);
                break;

            case Stage.GetPickup:
                if (marker) marker.gameObject.SetActive(true);
                mainText = "📦 Забери груз в жёлтой метке";
                subText = "Метка видна на миникарте (жёлтая точка)";
                timer -= Time.deltaTime;
                timerText = "⏱ Осталось: " + Mathf.CeilToInt(Mathf.Max(0f, timer)) + " сек";
                if (timer <= 0f) FailMission("Время вышло! Заказчик уехал…");
                else if (dist < 3.6f)
                {
                    packageMesh.gameObject.SetActive(true);
                    stage = Stage.Deliver;
                    reward = Mathf.RoundToInt(450f + Random.Range(0f, 400f));
                    timer = 70f;
                    SetNewTarget();
                    if (gm) gm.ShowToast("📦 Груз у тебя! Доставь его в новую метку. Награда: $" + reward, 3.2f);
                }
                break;

            case Stage.Deliver:
                if (marker) marker.gameObject.SetActive(true);
                mainText = "🚗 Доставь груз в метку";
                subText = "Награда: $" + reward + " · Осторожно, полиция!";
                timer -= Time.deltaTime;
                timerText = "⏱ Осталось: " + Mathf.CeilToInt(Mathf.Max(0f, timer)) + " сек";
                if (timer <= 0f) FailMission("Груз протух! Задание провалено.");
                else if (dist < 4.2f)
                {
                    packageMesh.gameObject.SetActive(false);
                    missionsCompleted++;
                    if (gm)
                    {
                        gm.AddMoney(reward);
                        gm.AddCrime(-30f, true);
                        gm.ShowToast("💸 Задание выполнено! +$" + reward + " (всего: " + missionsCompleted + ")", 3.4f);
                    }
                    stage = Stage.GetPickup;
                    timer = 90f;
                    SetNewTarget();
                }
                break;
        }

        if (packageMesh && packageMesh.gameObject.activeSelf)
        {
            if (player.currentVehicle)
            {
                packageMesh.position = player.currentVehicle.transform.position
                    - player.currentVehicle.transform.forward * 0.4f + Vector3.up * 2.15f;
            }
            else
            {
                packageMesh.position = player.transform.position - player.transform.forward * 0.35f + Vector3.up * 1.35f;
            }
            packageMesh.Rotate(0f, 90f * Time.deltaTime, 0f);
        }

        if (marker && marker.gameObject.activeInHierarchy)
        {
            markerBox.Rotate(0f, 120f * Time.deltaTime, 0f);
            float pulse = 1f + Mathf.Sin(Time.time * 4f) * 0.12f;
            marker.localScale = new Vector3(pulse, 1f, pulse);
        }

        if (gm)
        {
            if (gm.missionText) gm.missionText.text = mainText;
            if (gm.missionSubText) gm.missionSubText.text = subText;
            if (gm.missionTimerText) gm.missionTimerText.text = timerText;
        }
    }
}
