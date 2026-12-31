using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pedestrians walk a sidewalk loop around a block, flee from danger,
/// and can be knocked down (respawning far away after a while).
/// </summary>
public class PedestrianAI : MonoBehaviour
{
    public enum State { Walk, Flee, Down }

    public static readonly List<PedestrianAI> All = new List<PedestrianAI>();

    public Vector3[] loop;
    public int waypoint;
    public float walkSpeed = 1.5f;
    public State state = State.Walk;

    public Transform legL, legR, armL, armR;

    float timer;
    float phase;
    Vector3 fleeDir = Vector3.forward;

    void Start() { if (!All.Contains(this)) All.Add(this); }
    void OnDestroy() { All.Remove(this); }

    void Update()
    {
        if (state == State.Down)
        {
            timer -= Time.deltaTime;
            if (timer <= 0f) Respawn();
            return;
        }
        if (loop == null || loop.Length == 0) return;

        Vector3 moveDir;
        float speed;
        if (state == State.Flee)
        {
            timer -= Time.deltaTime;
            moveDir = fleeDir; speed = 5.6f;
            if (timer <= 0f)
            {
                state = State.Walk;
                // resume from nearest loop point
                float best = float.MaxValue;
                for (int i = 0; i < loop.Length; i++)
                {
                    float d = Vector3.Distance(transform.position, loop[i]);
                    if (d < best) { best = d; waypoint = i; }
                }
            }
        }
        else
        {
            Vector3 to = loop[waypoint] - transform.position; to.y = 0f;
            if (to.magnitude < 2.5f) waypoint = (waypoint + 1) % loop.Length;
            moveDir = to.normalized; speed = walkSpeed;

            // flee a fast player car nearby
            var player = PlayerController.Instance;
            if (player && player.currentVehicle && Mathf.Abs(player.currentVehicle.speed) > 7f &&
                Vector3.Distance(transform.position, player.currentVehicle.transform.position) < 8f)
                FleeFrom(player.currentVehicle.transform.position);
        }

        Vector3 prevPos = transform.position;
        transform.position += moveDir * (speed * Time.deltaTime);
        if (CityGenerator.Instance && CityGenerator.Instance.PointBlocked(transform.position.x, transform.position.z, 0.4f))
            transform.position = prevPos;
        else if (CityGenerator.Instance)
            transform.position = CityGenerator.Instance.CollideCircle(transform.position, 0.6f);
        transform.position = new Vector3(
            Mathf.Clamp(transform.position.x, -232f, 292f), transform.position.y,
            Mathf.Clamp(transform.position.z, -232f, 232f));

        float targetYaw = Mathf.Atan2(moveDir.x, moveDir.z) * Mathf.Rad2Deg;
        float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, targetYaw, 480f * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        phase += Time.deltaTime * speed * 2.2f;
        float swing = Mathf.Sin(phase) * 0.65f;
        if (legL) legL.localRotation = Quaternion.Euler(swing * Mathf.Rad2Deg, 0f, 0f);
        if (legR) legR.localRotation = Quaternion.Euler(-swing * Mathf.Rad2Deg, 0f, 0f);
        if (armL) armL.localRotation = Quaternion.Euler(-swing * Mathf.Rad2Deg, 0f, 0f);
        if (armR) armR.localRotation = Quaternion.Euler(swing * Mathf.Rad2Deg, 0f, 0f);
    }

    public void FleeFrom(Vector3 threatPos)
    {
        if (state != State.Walk) return;
        state = State.Flee;
        timer = 3f;
        fleeDir = transform.position - threatPos; fleeDir.y = 0f;
        if (fleeDir.sqrMagnitude < 0.01f) fleeDir = Vector3.forward;
        fleeDir.Normalize();
    }

    public void Down()
    {
        if (state == State.Down) return;
        state = State.Down;
        timer = 18f;
        transform.rotation = Quaternion.Euler(-90f, transform.eulerAngles.y, 0f);
        transform.position = new Vector3(transform.position.x, 0.35f, transform.position.z);
    }

    void Respawn()
    {
        state = State.Walk;
        transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        if (CityGenerator.Instance)
        {
            Vector3 p = CityGenerator.Instance.RandomSidewalkPoint();
            transform.position = p;
            loop = CityGenerator.Instance.BlockLoopAround(p.x, p.z, 21.8f);
            waypoint = 0;
        }
        transform.position = new Vector3(transform.position.x, 0f, transform.position.z);
    }
}
