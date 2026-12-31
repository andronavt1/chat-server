using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds the whole Leonida city in code when the scene starts playing:
/// roads, art-deco blocks with neon signs, palms, lamps, beach + ocean,
/// parked/traffic/police cars, pedestrians and the player.
/// (Guarded by Application.isPlaying so editor scene building never
/// accidentally bakes runtime objects/materials into the .unity file.)
/// </summary>
public class CityGenerator : MonoBehaviour
{
    public static CityGenerator Instance;

    public bool generateOnStart = true;
    public bool spawnPlayer = true;

    public static readonly float[] RoadCoords = { -180f, -120f, -60f, 0f, 60f, 120f, 180f };

    readonly List<Bounds> buildingBounds = new List<Bounds>();
    Transform cityRoot, carsRoot, pedsRoot;
    Material[] buildingMats;
    readonly List<Material> neonMats = new List<Material>();

    void Awake()
    {
        Instance = this;
        VehicleController.All.Clear();
        PedestrianAI.All.Clear();
        PoliceAI.All.Clear();
        if (!Application.isPlaying) return;
        if (generateOnStart) Generate();
    }

    // ------------------------------------------------------------------ API
    public Vector3 CollideCircle(Vector3 pos, float r)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var b in buildingBounds)
            {
                float nx = Mathf.Clamp(pos.x, b.min.x, b.max.x);
                float nz = Mathf.Clamp(pos.z, b.min.z, b.max.z);
                float dx = pos.x - nx, dz = pos.z - nz;
                float d2 = dx * dx + dz * dz;
                if (d2 >= r * r) continue;
                if (d2 > 0.000001f)
                {
                    float d = Mathf.Sqrt(d2);
                    pos.x = nx + dx / d * r;
                    pos.z = nz + dz / d * r;
                }
                else
                {
                    float l = pos.x - b.min.x, ri = b.max.x - pos.x, tp = pos.z - b.min.z, bt = b.max.z - pos.z;
                    float m = Mathf.Min(Mathf.Min(l, ri), Mathf.Min(tp, bt));
                    if (m == l) pos.x = b.min.x - r;
                    else if (m == ri) pos.x = b.max.x + r;
                    else if (m == tp) pos.z = b.min.z - r;
                    else pos.z = b.max.z + r;
                }
            }
        }
        pos.x = Mathf.Clamp(pos.x, -238f, 292f);
        pos.z = Mathf.Clamp(pos.z, -238f, 238f);
        return pos;
    }

    public bool PointBlocked(float x, float z, float pad)
    {
        foreach (var b in buildingBounds)
            if (x > b.min.x - pad && x < b.max.x + pad && z > b.min.z - pad && z < b.max.z + pad) return true;
        return false;
    }

    public bool NearRoad(float x, float z, float dist)
    {
        foreach (float c in RoadCoords) if (Mathf.Abs(x - c) < dist || Mathf.Abs(z - c) < dist) return true;
        return false;
    }

    public Vector3[] BlockLoopAround(float x, float z, float off)
    {
        float cx = 30f, cz = 30f, best = float.MaxValue;
        for (int i = 0; i < RoadCoords.Length - 1; i++)
            for (int j = 0; j < RoadCoords.Length - 1; j++)
            {
                float bx = (RoadCoords[i] + RoadCoords[i + 1]) / 2f;
                float bz = (RoadCoords[j] + RoadCoords[j + 1]) / 2f;
                float d = Vector2.Distance(new Vector2(x, z), new Vector2(bx, bz));
                if (d < best) { best = d; cx = bx; cz = bz; }
            }
        return new[]
        {
            new Vector3(cx - off, 0f, cz - off), new Vector3(cx + off, 0f, cz - off),
            new Vector3(cx + off, 0f, cz + off), new Vector3(cx - off, 0f, cz + off)
        };
    }

    public Vector3[] NearestRoadLoop(float x, float z)
    {
        float bx = RoadCoords[0], bz = RoadCoords[0], best = float.MaxValue;
        for (int i = 0; i < RoadCoords.Length - 1; i++)
            for (int j = 0; j < RoadCoords.Length - 1; j++)
            {
                float cx = (RoadCoords[i] + RoadCoords[i + 1]) / 2f;
                float cz = (RoadCoords[j] + RoadCoords[j + 1]) / 2f;
                float d = Vector2.Distance(new Vector2(x, z), new Vector2(cx, cz));
                if (d < best) { best = d; bx = RoadCoords[i]; bz = RoadCoords[j]; }
            }
        const float off = 3.4f, span = 56f;
        var pts = new List<Vector3>
        {
            new Vector3(bx + off, 0f, bz + off), new Vector3(bx + span, 0f, bz + off),
            new Vector3(bx + span, 0f, bz + span), new Vector3(bx + off, 0f, bz + span)
        };
        if (Random.value < 0.5f) pts.Reverse();
        return pts.ToArray();
    }

    public Vector3 RandomMissionPoint()
    {
        for (int i = 0; i < 40; i++)
        {
            float x = RoadCoords[Random.Range(0, RoadCoords.Length)] + new[] { -11f, 0f, 11f }[Random.Range(0, 3)];
            float z = RoadCoords[Random.Range(0, RoadCoords.Length)] + new[] { -11f, 0f, 11f }[Random.Range(0, 3)];
            x = Mathf.Clamp(x, -215f, 215f); z = Mathf.Clamp(z, -215f, 215f);
            if (!PointBlocked(x, z, 3f)) return new Vector3(x, 0f, z);
        }
        return Vector3.zero;
    }

    public Vector3 RandomSidewalkPoint()
    {
        for (int tries = 0; tries < 20; tries++)
        {
            float bx = RoadCoords[Random.Range(0, RoadCoords.Length - 1)] + 30f;
            float bz = RoadCoords[Random.Range(0, RoadCoords.Length - 1)] + 30f;
            var loop = BlockLoopAround(bx, bz, 21.8f);
            Vector3 p = loop[Random.Range(0, 4)] + new Vector3(Random.Range(-4f, 4f), 0f, Random.Range(-4f, 4f));
            if (!PointBlocked(p.x, p.z, 1f)) return p;
        }
        return new Vector3(10f, 0f, 10f);
    }

    public void MaintainPolice(int stars)
    {
        int want = stars == 0 ? 0 : Mathf.Min(6, stars + 1);
        var player = PlayerController.Instance;

        // despawn far police when calm
        if (stars == 0 && player)
        {
            var copy = new List<PoliceAI>(PoliceAI.All);
            foreach (var p in copy)
            {
                if (!p) continue;
                if (Vector3.Distance(p.transform.position, player.transform.position) > 60f)
                    Destroy(p.gameObject);
            }
        }
        PoliceAI.All.RemoveAll(p => !p);
        if (!player || PoliceAI.All.Count >= want) return;

        for (int tries = 0; tries < 30; tries++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f), d = Random.Range(48f, 78f);
            float x = player.transform.position.x + Mathf.Cos(ang) * d;
            float z = player.transform.position.z + Mathf.Sin(ang) * d;
            if (Mathf.Abs(x) > 225f || Mathf.Abs(z) > 225f) continue;
            float rx = NearestCoord(x), rz = NearestCoord(z);
            bool onX = Mathf.Abs(rx - x) < 14f;
            Vector3 pos = onX ? new Vector3(rx, 0f, z) : new Vector3(x, 0f, rz);
            if (PointBlocked(pos.x, pos.z, 2.5f)) continue;
            CreateCar("police", pos, Random.Range(0f, 360f), Color.white, "sedan");
            var gm = GameManager.Instance;
            if (gm) gm.ShowToast("🚨 Полиция преследует тебя!", 2f);
            return;
        }
    }

    float NearestCoord(float v)
    {
        float best = RoadCoords[0];
        foreach (float c in RoadCoords) if (Mathf.Abs(c - v) < Mathf.Abs(best - v)) best = c;
        return best;
    }

    public void ClearPolice()
    {
        var copy = new List<PoliceAI>(PoliceAI.All);
        foreach (var p in copy) if (p) Destroy(p.gameObject);
        PoliceAI.All.Clear();
    }

    // ------------------------------------------------------------ GENERATION
    public void Generate()
    {
        if (transform.Find("CityRoot") != null) return; // already built

        cityRoot = new GameObject("CityRoot").transform; cityRoot.SetParent(transform, false);
        carsRoot = new GameObject("Cars").transform; carsRoot.SetParent(transform, false);
        pedsRoot = new GameObject("Pedestrians").transform; pedsRoot.SetParent(transform, false);

        buildingMats = new[]
        {
            MakeBuildingMaterial(new Color(0.97f, 0.78f, 0.85f)), MakeBuildingMaterial(new Color(0.66f, 0.90f, 0.88f)),
            MakeBuildingMaterial(new Color(1f, 0.89f, 0.64f)),   MakeBuildingMaterial(new Color(0.96f, 0.94f, 0.90f)),
            MakeBuildingMaterial(new Color(1f, 0.71f, 0.64f)),   MakeBuildingMaterial(new Color(0.74f, 0.88f, 1f)),
            MakeBuildingMaterial(new Color(1f, 0.84f, 1f))
        };
        foreach (var c in new[] { new Color(1f, 0.18f, 0.53f), new Color(0f, 0.9f, 1f), new Color(1f, 0.82f, 0.25f), new Color(0.49f, 1f, 0.54f) })
        {
            var m = new Material(Shader.Find("Standard")) { color = Color.black };
            m.SetColor("_EmissionColor", c * 2.2f);
            neonMats.Add(m);
        }

        BuildGroundAndRoads();
        BuildBuildings();
        BuildNatureAndProps();
        BuildCars();
        BuildPedestrians();
        if (spawnPlayer) BuildPlayer();
        BuildCashPickups();
        EnsureMainCamera();
    }

    void BuildGroundAndRoads()
    {
        var grass = Mat(new Color(0.44f, 0.62f, 0.37f), 1f, 0f);
        var concrete = Mat(new Color(0.73f, 0.67f, 0.59f), 1f, 0f);
        var road = Mat(new Color(0.18f, 0.19f, 0.22f), 0.95f, 0f);
        var walk = Mat(new Color(0.84f, 0.80f, 0.72f), 1f, 0f);
        var sand = Mat(new Color(0.94f, 0.86f, 0.67f), 1f, 0f);
        var oceanMat = Mat(new Color(0.07f, 0.53f, 0.66f), 0.25f, 0.1f);
        var lineMat = Mat(new Color(1f, 0.91f, 0.66f), 0.6f, 0f);

        Box("OuterGround", cityRoot, new Vector3(0f, -0.3f, 0f), new Vector3(2400f, 0.5f, 2400f), grass, true, false);
        Box("CityBase", cityRoot, new Vector3(0f, -0.05f, 0f), new Vector3(480f, 0.1f, 480f), concrete, true, false);
        Box("Beach", cityRoot, new Vector3(252f, -0.04f, 0f), new Vector3(60f, 0.12f, 560f), sand, false, false);
        Box("Ocean", cityRoot, new Vector3(480f, -0.06f, 0f), new Vector3(420f, 0.1f, 1200f), oceanMat, false, false);

        foreach (float c in RoadCoords)
        {
            Box("Sidewalk", cityRoot, new Vector3(c, 0.01f, 0f), new Vector3(19f, 0.04f, 470f), walk, false, false);
            Box("Sidewalk", cityRoot, new Vector3(0f, 0.011f, c), new Vector3(470f, 0.04f, 19f), walk, false, false);
            Box("Road", cityRoot, new Vector3(c, 0.02f, 0f), new Vector3(14f, 0.04f, 470f), road, false, false);
            Box("Road", cityRoot, new Vector3(0f, 0.021f, c), new Vector3(470f, 0.04f, 14f), road, false, false);
            Box("CenterLine", cityRoot, new Vector3(c, 0.045f, 0f), new Vector3(0.35f, 0.01f, 470f), lineMat, false, false);
            Box("CenterLine", cityRoot, new Vector3(0f, 0.046f, c), new Vector3(470f, 0.01f, 0.35f), lineMat, false, false);
        }
    }

    void BuildBuildings()
    {
        for (int bx = 0; bx < RoadCoords.Length - 1; bx++)
            for (int bz = 0; bz < RoadCoords.Length - 1; bz++)
            {
                float x0 = RoadCoords[bx] + 9f, x1 = RoadCoords[bx + 1] - 9f;
                float z0 = RoadCoords[bz] + 9f, z1 = RoadCoords[bz + 1] - 9f;
                float cx = (x0 + x1) / 2f, cz = (z0 + z1) / 2f;
                bool downtown = Mathf.Abs(cx) < 70f && Mathf.Abs(cz) < 70f;
                foreach (float lx in new[] { cx - 11f, cx + 11f })
                    foreach (float lz in new[] { cz - 11f, cz + 11f })
                    {
                        if (Random.value < 0.14f) continue;
                        float h = downtown ? Random.Range(22f, 52f) : Random.Range(7f, 24f);
                        MakeBuilding(lx + Random.Range(-2f, 2f), lz + Random.Range(-2f, 2f),
                                     Random.Range(15f, 20f), Random.Range(15f, 20f), h);
                    }
                if (Random.value < 0.5f)
                    MakeBuilding(cx + Random.Range(-4f, 4f), cz + Random.Range(-4f, 4f),
                                 Random.Range(12f, 17f), Random.Range(12f, 17f), Random.Range(6f, 14f));
            }
        MakeBuilding(205f, -40f, 26f, 26f, 58f);   // beach hotel tower
        MakeBuilding(-205f, 120f, 30f, 24f, 20f);  // mall
    }

    void MakeBuilding(float x, float z, float w, float d, float h)
    {
        var mat = buildingMats[Random.Range(0, buildingMats.Length)];
        Box("Building", cityRoot, new Vector3(x, h / 2f, z), new Vector3(w, h, d), mat, true, true);
        buildingBounds.Add(new Bounds(new Vector3(x, h / 2f, z), new Vector3(w, h, d)));
        var roofMat = Mat(new Color(0.29f, 0.27f, 0.35f), 0.9f, 0f);
        // NOTE: parent is cityRoot (unscaled) — parenting to the scaled building mesh would multiply offsets!
        Box("RoofTrim", cityRoot, new Vector3(x, h + 0.2f, z), new Vector3(w + 0.6f, 0.5f, d + 0.6f), roofMat, false, true);

        if (Random.value < 0.4f && h < 32f)
        {
            var neon = neonMats[Random.Range(0, neonMats.Count)];
            int side = Random.Range(0, 4);
            Vector3 pos; Vector3 scale;
            if (side == 0) { pos = new Vector3(x, h - 2f, z - d / 2f - 0.06f); scale = new Vector3(w * 0.7f, 1.4f, 0.1f); }
            else if (side == 1) { pos = new Vector3(x, h - 2f, z + d / 2f + 0.06f); scale = new Vector3(w * 0.7f, 1.4f, 0.1f); }
            else if (side == 2) { pos = new Vector3(x - w / 2f - 0.06f, h - 2f, z); scale = new Vector3(0.1f, 1.4f, d * 0.7f); }
            else { pos = new Vector3(x + w / 2f + 0.06f, h - 2f, z); scale = new Vector3(0.1f, 1.4f, d * 0.7f); }
            Box("NeonSign", cityRoot, pos, scale, neon, false, false);
        }
    }

    void BuildNatureAndProps()
    {
        var trunkMat = Mat(new Color(0.54f, 0.41f, 0.27f), 0.95f, 0f);
        var leafMat = Mat(new Color(0.18f, 0.62f, 0.36f), 0.8f, 0f);
        for (int i = 0; i < 26; i++)
        {
            float z = Random.Range(-230f, 230f), x = 238f + Random.Range(0f, 12f);
            if (!PointBlocked(x, z, 2f)) MakePalm(x, z, Random.Range(0.9f, 1.5f), trunkMat, leafMat);
        }
        for (int i = 0; i < 34; i++)
        {
            float x = RoadCoords[Random.Range(0, RoadCoords.Length)] + (Random.value < 0.5f ? -10f : 10f);
            float z = Random.Range(-225f, 225f);
            if (!NearRoad(x, z, 7f) && !PointBlocked(x, z, 2.5f)) MakePalm(x, z, Random.Range(0.8f, 1.3f), trunkMat, leafMat);
        }

        var poleMat = Mat(new Color(0.24f, 0.27f, 0.33f), 0.6f, 0.4f);
        var bulbMat = new Material(Shader.Find("Standard")) { color = Color.black };
        bulbMat.SetColor("_EmissionColor", new Color(1f, 0.85f, 0.54f) * 2.4f);
        foreach (float cx in RoadCoords)
            foreach (float cz in RoadCoords)
            {
                if (Random.value < 0.45f) continue;
                var g = new GameObject("StreetLamp"); g.transform.SetParent(cityRoot, false);
                g.transform.position = new Vector3(cx + (Random.value < 0.5f ? -9f : 9f), 0f, cz + (Random.value < 0.5f ? -9f : 9f));
                Cylinder("Pole", g.transform, new Vector3(0f, 2.5f, 0f), 0.1f, 5f, poleMat, false, true);
                Sphere("Bulb", g.transform, new Vector3(0f, 5.1f, 0f), 0.32f, bulbMat, false, false);
            }

        var cloudMat = new Material(Shader.Find("Standard")) { color = new Color(1f, 1f, 1f, 0.75f) };
        cloudMat.SetFloat("_Mode", 3f);
        cloudMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        cloudMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        cloudMat.EnableKeyword("_ALPHABLEND_ON");
        cloudMat.renderQueue = 3000;
        for (int i = 0; i < 9; i++)
        {
            var g = new GameObject("Cloud"); g.transform.SetParent(cityRoot, false);
            g.transform.position = new Vector3(Random.Range(-400f, 500f), Random.Range(75f, 115f), Random.Range(-350f, 350f));
            for (int j = 0; j < 4; j++)
            {
                var s = Sphere("CloudPuff", g.transform, new Vector3(j * Random.Range(6f, 11f) - 12f, Random.Range(-1f, 2f), Random.Range(-4f, 4f)),
                               Random.Range(6f, 13f), cloudMat, false, false);
                s.localScale = new Vector3(s.localScale.x, s.localScale.y * 0.45f, s.localScale.z);
            }
        }

        var mountainMat = Mat(new Color(0.48f, 0.37f, 0.56f), 1f, 0f);
        for (int i = 0; i < 6; i++)
        {
            var cone = Cone("Mountain", cityRoot, new Vector3(Random.Range(-560f, -420f), 20f, Random.Range(-380f, 380f)),
                            Random.Range(60f, 110f), Random.Range(50f, 95f), mountainMat);
            cone.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        }
    }

    void MakePalm(float x, float z, float s, Material trunkMat, Material leafMat)
    {
        var g = new GameObject("Palm"); g.transform.SetParent(cityRoot, false);
        g.transform.position = new Vector3(x, 0f, z);
        var trunk = Cylinder("Trunk", g.transform, new Vector3(0f, 2.6f * s, 0f), 0.28f * s, 5.2f * s, trunkMat, false, true);
        trunk.rotation = Quaternion.Euler(0f, 0f, Random.Range(-7f, 7f));
        for (int i = 0; i < 6; i++)
        {
            var pivot = new GameObject("LeafPivot"); pivot.transform.SetParent(g.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 5.2f * s, 0f);
            pivot.transform.rotation = Quaternion.Euler(0f, i * 60f + Random.Range(-17f, 17f), -Random.Range(20f, 40f));
            Box("Leaf", pivot.transform, new Vector3(1.7f * s, 0f, 0f), new Vector3(3.4f * s, 0.06f, 0.7f * s), leafMat, false, false);
        }
    }

    void BuildCars()
    {
        var palette = new[]
        {
            new Color(1f, 0.18f, 0.53f), new Color(0f, 0.66f, 0.91f), new Color(1f, 0.82f, 0.25f),
            new Color(1f, 0.34f, 0.13f), new Color(0.49f, 1f, 0.54f), new Color(0.96f, 0.96f, 0.96f),
            new Color(0.13f, 0.13f, 0.13f), new Color(1f, 0.55f, 0f), new Color(0.62f, 0.31f, 0.87f),
            new Color(0f, 0.9f, 0.78f)
        };
        string[] types = { "sedan", "sedan", "suv", "pickup", "van", "sedan" };

        // parked cars in empty lots
        for (int i = 0; i < 16; i++)
            for (int tries = 0; tries < 30; tries++)
            {
                float x = Random.Range(-205f, 205f), z = Random.Range(-205f, 205f);
                if (NearRoad(x, z, 11f) || PointBlocked(x, z, 2.6f)) continue;
                CreateCar("parked", new Vector3(x, 0f, z), Random.Range(0, 4) * 90f,
                          palette[Random.Range(0, palette.Length)], types[Random.Range(0, types.Length)]);
                break;
            }

        // traffic around random blocks, staggered along loops
        for (int i = 0; i < 18; i++)
        {
            var loop = NearestRoadLoop(Random.Range(-180f, 180f), Random.Range(-180f, 180f));
            int k = Random.Range(0, 4);
            Vector3 a = loop[k], b = loop[(k + 1) % 4];
            Vector3 pos = Vector3.Lerp(a, b, Random.value);
            float yaw = Mathf.Atan2(b.x - a.x, b.z - a.z) * Mathf.Rad2Deg;
            var car = CreateCar("traffic", pos, yaw, palette[Random.Range(0, palette.Length)], types[Random.Range(0, types.Length)]);
            var ai = car.GetComponent<TrafficAI>();
            if (ai) { ai.loop = loop; ai.waypoint = (k + 1) % 4; }
        }

        // player's pink starter car near spawn
        var starter = CreateCar("parked", new Vector3(10f, 0f, 18f), 0f, new Color(1f, 0.18f, 0.53f), "sedan");
        starter.maxSpeed = 42f;
    }

    VehicleController CreateCar(string kind, Vector3 pos, float yawDeg, Color color, string type)
    {
        bool police = kind == "police";
        var group = new GameObject(police ? "PoliceCar" : "Car");
        group.transform.SetParent(carsRoot, false);
        group.transform.position = pos;
        group.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

        var bodyMat = Mat(police ? new Color(0.95f, 0.95f, 0.95f) : color, 0.32f, 0.65f);
        var glassMat = Mat(new Color(0.06f, 0.09f, 0.15f), 0.15f, 0.7f);
        float len = type == "van" ? 4.9f : type == "pickup" ? 4.7f : 4.25f;

        if (type == "van")
        {
            Box("VanBody", group.transform, new Vector3(0f, 1.05f, 0f), new Vector3(1.9f, 1.35f, len), bodyMat, true, true);
            Box("Windshield", group.transform, new Vector3(0f, 1.3f, len / 2f + 0.03f), new Vector3(1.6f, 0.6f, 0.12f), glassMat, false, false);
        }
        else
        {
            Box("Body", group.transform, new Vector3(0f, 0.68f, 0f), new Vector3(1.9f, 0.85f, len), bodyMat, true, true);
            if (type == "sedan" || type == "suv")
            {
                float cabLen = type == "suv" ? 2.6f : 2.1f;
                float cabH = type == "suv" ? 0.95f : 0.72f;
                float cabZ = type == "suv" ? -0.2f : -0.25f;
                Box("Cabin", group.transform, new Vector3(0f, 1.5f, cabZ), new Vector3(1.7f, cabH, cabLen), glassMat, false, true);
                Box("Roof", group.transform, new Vector3(0f, 1.5f + cabH / 2f + 0.05f, cabZ), new Vector3(1.66f, 0.1f, cabLen - 0.2f), bodyMat, false, false);
            }
            else if (type == "pickup")
            {
                Box("Cab", group.transform, new Vector3(0f, 1.5f, 0.7f), new Vector3(1.75f, 0.8f, 1.7f), glassMat, false, true);
                Box("Bed", group.transform, new Vector3(0f, 1.05f, -1.35f), new Vector3(1.85f, 0.5f, 2.1f), bodyMat, false, false);
            }
        }

        if (police)
        {
            Box("Stripe", group.transform, new Vector3(0f, 0.72f, 0f), new Vector3(1.94f, 0.34f, len * 0.96f),
                Mat(new Color(0.08f, 0.13f, 0.24f), 0.4f, 0.3f), false, false);
            Box("LightBarBase", group.transform, new Vector3(0f, 2.02f, -0.2f), new Vector3(0.7f, 0.16f, 0.9f),
                Mat(new Color(0.13f, 0.13f, 0.13f), 0.5f, 0f), false, false);
        }

        // wheels on pivots (pivot spins around X)
        var wheelMat = Mat(new Color(0.08f, 0.08f, 0.08f), 0.9f, 0f);
        var pivots = new List<Transform>();
        foreach (float wx in new[] { 0.98f, -0.98f })
            foreach (float wz in new[] { len / 2f - 0.8f, -len / 2f + 0.8f })
            {
                var pivot = new GameObject("WheelPivot");
                pivot.transform.SetParent(group.transform, false);
                pivot.transform.localPosition = new Vector3(wx, 0.4f, wz);
                var wheel = Cylinder("Wheel", pivot.transform, Vector3.zero, 0.4f, 0.3f, wheelMat, false, false);
                wheel.rotation = Quaternion.Euler(0f, 0f, 90f);
                pivots.Add(pivot.transform);
            }

        // lights
        var headMat = new Material(Shader.Find("Standard")) { color = Color.black };
        headMat.SetColor("_EmissionColor", new Color(1f, 0.93f, 0.6f) * 2f);
        var tailMat = new Material(Shader.Find("Standard")) { color = Color.black };
        tailMat.SetColor("_EmissionColor", new Color(1f, 0.2f, 0.27f) * 1.6f);
        foreach (float lx in new[] { 0.62f, -0.62f })
        {
            Box("Headlight", group.transform, new Vector3(lx, 0.78f, len / 2f + 0.03f), new Vector3(0.4f, 0.18f, 0.08f), headMat, false, false);
            Box("Taillight", group.transform, new Vector3(lx, 0.78f, -len / 2f - 0.03f), new Vector3(0.4f, 0.18f, 0.08f), tailMat, false, false);
        }

        // damage smoke
        var smokeGo = new GameObject("Smoke");
        smokeGo.transform.SetParent(group.transform, false);
        smokeGo.transform.localPosition = new Vector3(0f, 0.9f, len / 2f - 0.6f);
        var smoke = smokeGo.AddComponent<ParticleSystem>();
        var main = smoke.main;
        main.duration = 1.2f; main.startLifetime = 1f; main.startSpeed = 1.5f; main.startSize = 0.5f; main.maxParticles = 40;
        smoke.Stop();

        var vehicle = group.AddComponent<VehicleController>();
        vehicle.isPolice = police;
        vehicle.isParked = kind == "parked";
        vehicle.maxSpeed = Random.Range(29f, 40f);
        vehicle.wheelPivots = pivots.ToArray();
        vehicle.smoke = smoke;

        if (police)
        {
            var redMat = new Material(Shader.Find("Standard")) { color = new Color(1f, 0.1f, 0.1f) };
            redMat.SetColor("_EmissionColor", new Color(1f, 0.1f, 0.1f) * 3f);
            var blueMat = new Material(Shader.Find("Standard")) { color = new Color(0.1f, 0.3f, 1f) };
            blueMat.SetColor("_EmissionColor", new Color(0.1f, 0.3f, 1f) * 3f);
            var red = Box("SirenRed", group.transform, new Vector3(-0.19f, 2.14f, -0.2f), new Vector3(0.3f, 0.2f, 0.42f), redMat, false, false);
            var blue = Box("SirenBlue", group.transform, new Vector3(0.19f, 2.14f, -0.2f), new Vector3(0.3f, 0.2f, 0.42f), blueMat, false, false);
            vehicle.redLightBar = red.GetComponent<Renderer>();
            vehicle.blueLightBar = blue.GetComponent<Renderer>();
            var ai = group.AddComponent<PoliceAI>();
            ai.cruise = 17f; ai.maxChaseSpeed = 42f;
        }
        else if (kind == "traffic")
        {
            var ai = group.AddComponent<TrafficAI>();
            ai.loop = NearestRoadLoop(pos.x, pos.z);
            ai.waypoint = 0;
            ai.cruise = Random.Range(8.5f, 13f);
        }
        return vehicle;
    }

    void BuildPedestrians()
    {
        var shirts = new[]
        {
            new Color(1f, 0.18f, 0.53f), new Color(0f, 0.74f, 0.83f), new Color(1f, 0.82f, 0.25f),
            new Color(0.49f, 1f, 0.54f), new Color(1f, 0.55f, 0.18f), new Color(1f, 1f, 1f),
            new Color(0.62f, 0.31f, 0.87f), new Color(0.94f, 0.28f, 0.44f)
        };
        var pants = new[]
        {
            new Color(0.13f, 0.19f, 0.29f), new Color(0.24f, 0.27f, 0.33f),
            new Color(0.13f, 0.13f, 0.13f), new Color(0.54f, 0.35f, 0.17f)
        };
        var skins = new[]
        {
            new Color(0.95f, 0.76f, 0.49f), new Color(0.88f, 0.67f, 0.41f),
            new Color(0.55f, 0.33f, 0.14f), new Color(1f, 0.86f, 0.67f), new Color(0.78f, 0.53f, 0.26f)
        };
        var hairs = new[]
        {
            new Color(0.17f, 0.11f, 0.07f), new Color(0.07f, 0.07f, 0.07f),
            new Color(0.54f, 0.35f, 0.17f), new Color(0.85f, 0.76f, 0.48f)
        };

        for (int i = 0; i < 24; i++)
        {
            Vector3 p = RandomSidewalkPoint();
            var person = CreatePerson(p, shirts[Random.Range(0, shirts.Length)], pants[Random.Range(0, pants.Length)],
                                      skins[Random.Range(0, skins.Length)], hairs[Random.Range(0, hairs.Length)],
                                      Random.value < 0.45f, false);
            var ai = person.GetComponent<PedestrianAI>();
            ai.loop = BlockLoopAround(p.x, p.z, 21.8f);
            ai.walkSpeed = Random.Range(1.1f, 1.9f);
            ai.waypoint = Random.Range(0, 4);
        }
    }

    GameObject CreatePerson(Vector3 pos, Color shirt, Color pants, Color skin, Color hair, bool female, bool isPlayer)
    {
        var group = new GameObject(isPlayer ? "Player" : "Pedestrian");
        group.transform.SetParent(isPlayer ? transform : pedsRoot, false);
        group.transform.position = pos;
        group.transform.rotation = Quaternion.Euler(0f, isPlayer ? 180f : Random.Range(0f, 360f), 0f);

        var pantsMat = Mat(pants, 0.9f, 0f);
        var shirtMat = Mat(shirt, 0.85f, 0f);
        var skinMat = Mat(skin, 0.7f, 0f);
        var hairMat = Mat(hair, 0.95f, 0f);

        Transform legL = LimbPivot(group.transform, new Vector3(-0.15f, 0.88f, 0f));
        Box("LegL", legL, new Vector3(0f, -0.41f, 0f), new Vector3(0.2f, 0.82f, 0.22f), pantsMat, false, true);
        Transform legR = LimbPivot(group.transform, new Vector3(0.15f, 0.88f, 0f));
        Box("LegR", legR, new Vector3(0f, -0.41f, 0f), new Vector3(0.2f, 0.82f, 0.22f), pantsMat, false, true);

        Box("Torso", group.transform, new Vector3(0f, 1.26f, 0f), new Vector3(0.56f, 0.72f, 0.3f), shirtMat, false, true);

        Transform armL = LimbPivot(group.transform, new Vector3(-0.37f, 1.56f, 0f));
        Box("ArmL", armL, new Vector3(0f, -0.36f, 0f), new Vector3(0.17f, 0.72f, 0.19f), shirtMat, false, true);
        Transform armR = LimbPivot(group.transform, new Vector3(0.37f, 1.56f, 0f));
        Box("ArmR", armR, new Vector3(0f, -0.36f, 0f), new Vector3(0.17f, 0.72f, 0.19f), shirtMat, false, true);

        Box("Head", group.transform, new Vector3(0f, 1.88f, 0f), new Vector3(0.37f, 0.4f, 0.36f), skinMat, false, true);
        if (female)
        {
            Box("HairTop", group.transform, new Vector3(0f, 2.02f, -0.03f), new Vector3(0.41f, 0.18f, 0.4f), hairMat, false, false);
            Box("HairBack", group.transform, new Vector3(0f, 1.6f, -0.2f), new Vector3(0.4f, 0.75f, 0.1f), hairMat, false, false);
        }
        else
        {
            Box("Hair", group.transform, new Vector3(0f, 2.1f, 0f), new Vector3(0.41f, 0.16f, 0.4f), hairMat, false, false);
        }

        if (isPlayer)
        {
            var cc = group.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 1f, 0f);
            cc.height = 1.8f; cc.radius = 0.35f;
            var pc = group.AddComponent<PlayerController>();
            pc.legL = legL; pc.legR = legR; pc.armL = armL; pc.armR = armR;
        }
        else
        {
            var ai = group.AddComponent<PedestrianAI>();
            ai.legL = legL; ai.legR = legR; ai.armL = armL; ai.armR = armR;
        }
        return group;
    }

    Transform LimbPivot(Transform parent, Vector3 pos)
    {
        var pivot = new GameObject("LimbPivot");
        pivot.transform.SetParent(parent, false);
        pivot.transform.localPosition = pos;
        return pivot.transform;
    }

    void BuildPlayer()
    {
        CreatePerson(new Vector3(6f, 0f, 24f),
                     new Color(0f, 0.76f, 0.66f), new Color(0.11f, 0.15f, 0.21f),
                     new Color(0.88f, 0.67f, 0.41f), new Color(0.1f, 0.07f, 0.06f),
                     true, true);
    }

    void BuildCashPickups()
    {
        var cashMat = new Material(Shader.Find("Standard")) { color = new Color(0.11f, 0.48f, 0.2f) };
        cashMat.SetColor("_EmissionColor", new Color(0.18f, 1f, 0.42f) * 0.7f);
        var bandMat = Mat(new Color(1f, 0.91f, 0.66f), 0.6f, 0f);
        for (int i = 0; i < 10; i++)
        {
            var g = new GameObject("CashPickup");
            g.transform.SetParent(cityRoot, false);
            Vector3 p = RandomMissionPoint();
            g.transform.position = new Vector3(p.x, 1f, p.z);
            Box("CashBox", g.transform, Vector3.zero, new Vector3(0.7f, 0.45f, 0.5f), cashMat, false, true);
            Box("CashBand", g.transform, Vector3.zero, new Vector3(0.72f, 0.1f, 0.52f), bandMat, false, false);
            g.AddComponent<CashPickup>();
        }
    }

    void EnsureMainCamera()
    {
        if (Camera.main) return;
        var go = new GameObject("Main Camera");
        go.tag = "MainCamera";
        var cam = go.AddComponent<Camera>();
        cam.fieldOfView = 62f;
        go.AddComponent<AudioListener>();
        go.AddComponent<ThirdPersonCamera>();
        go.transform.position = new Vector3(6f, 6f, 38f);
    }

    // ------------------------------------------------------------ helpers
    static Material Mat(Color color, float roughness, float metallic)
    {
        var m = new Material(Shader.Find("Standard")) { color = color };
        m.SetFloat("_Glossiness", 1f - roughness);
        m.SetFloat("_Metallic", metallic);
        return m;
    }

    Material MakeBuildingMaterial(Color baseColor)
    {
        var tex = new Texture2D(128, 256);
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 128; x++)
                tex.SetPixel(x, y, baseColor);
        var lit = new[] { new Color(1f, 0.85f, 0.54f), new Color(1f, 0.95f, 0.69f), new Color(1f, 0.7f, 0.36f) };
        var dark = new[] { new Color(0.13f, 0.19f, 0.29f), new Color(0.18f, 0.24f, 0.36f), new Color(0.09f, 0.14f, 0.22f) };
        for (int wy = 8; wy < 248; wy += 18)
            for (int wx = 8; wx < 120; wx += 20)
            {
                Color wc = Random.value < 0.35f ? lit[Random.Range(0, lit.Length)] : dark[Random.Range(0, dark.Length)];
                for (int dy = 0; dy < 11; dy++)
                    for (int dx = 0; dx < 12; dx++)
                        tex.SetPixel(wx + dx, wy + dy, wc);
            }
        tex.Apply();
        var m = new Material(Shader.Find("Standard")) { mainTexture = tex, color = Color.white };
        m.SetFloat("_Glossiness", 0.15f);
        return m;
    }

    Transform Box(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool withCollider, bool castShadow)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        if (mat) r.sharedMaterial = mat;
        r.shadowCastingMode = castShadow ? UnityEngine.Rendering.ShadowCastingMode.On
                                         : UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadow = true;
        if (!withCollider) Destroy(go.GetComponent<Collider>());
        return go.transform;
    }

    Transform Cylinder(string name, Transform parent, Vector3 localPos, float radius, float height, Material mat, bool withCollider, bool castShadow)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = new Vector3(radius * 2f, height / 2f, radius * 2f);
        var r = go.GetComponent<Renderer>();
        if (mat) r.sharedMaterial = mat;
        r.shadowCastingMode = castShadow ? UnityEngine.Rendering.ShadowCastingMode.On
                                         : UnityEngine.Rendering.ShadowCastingMode.Off;
        if (!withCollider) Destroy(go.GetComponent<Collider>());
        return go.transform;
    }

    Transform Sphere(string name, Transform parent, Vector3 localPos, float radius, Material mat, bool withCollider, bool castShadow)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = new Vector3(radius * 2f, radius * 2f, radius * 2f);
        var r = go.GetComponent<Renderer>();
        if (mat) r.sharedMaterial = mat;
        r.shadowCastingMode = castShadow ? UnityEngine.Rendering.ShadowCastingMode.On
                                         : UnityEngine.Rendering.ShadowCastingMode.Off;
        if (!withCollider) Destroy(go.GetComponent<Collider>());
        return go.transform;
    }

    Transform Cone(string name, Transform parent, Vector3 localPos, float radius, float height, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cone);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = new Vector3(radius * 2f, height / 2f, radius * 2f);
        var r = go.GetComponent<Renderer>();
        if (mat) r.sharedMaterial = mat;
        r.receiveShadow = true;
        Destroy(go.GetComponent<Collider>());
        return go.transform;
    }
}
