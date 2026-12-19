using UnityEngine;

public class Projectile : MonoBehaviour
{
    [SerializeField] float speed = 30f;
    [SerializeField] GameObject projectileHitVFX;

    Rigidbody rb;

    int damage;
    bool hasHit;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    void Start()
    {
        rb.linearVelocity = transform.forward * speed;
    }

    public void Init(int damage) 
    {
        this.damage = damage;
    }

    void OnTriggerEnter(Collider other) 
    {
        // It can touch two colliders in one physics step: it only hits once.
        if (hasHit) return;
        hasHit = true;

        PlayerHealth playerHealth = other.GetComponent<PlayerHealth>();
        Vector3 from = transform.position - rb.linearVelocity.normalized;
        if (playerHealth) playerHealth.TakeDamage(damage, from);
        else
        {
            // Vehicles can be shot to pieces.
            Vehicle vehicle = other.GetComponentInParent<Vehicle>();
            if (vehicle) vehicle.TakeDamage(damage, from);
        }

        Instantiate(projectileHitVFX, transform.position, Quaternion.identity);
        Destroy(this.gameObject);
    }
}