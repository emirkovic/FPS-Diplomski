using UnityEngine;
using UnityEngine.AI;
using StarterAssets;

public class Robot : MonoBehaviour
{
    FirstPersonController player;
    NavMeshAgent agent;

    const string PLAYER_TAG = "Player";

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
    }
    void Start()
    {
        player = FindAnyObjectByType<FirstPersonController>();
    }

    void Update()
    {
        if (!player) return;
        agent.SetDestination(player.transform.position);
    }

    void OnTriggerEnter(Collider other)
    {
        // It also blows up against a vehicle with the player in it.
        if (other.CompareTag(PLAYER_TAG) || IsManned(other))
        {
            EnemyHealth enemyHealth = GetComponent<EnemyHealth>();
            enemyHealth.SelfDestruct();
        }
    }

    static bool IsManned(Collider other)
    {
        Vehicle vehicle = other.GetComponentInParent<Vehicle>();
        return vehicle && !vehicle.IsDestroyed && vehicle.HasOccupants;
    }
}
