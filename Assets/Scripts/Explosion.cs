using System.Collections.Generic;
using UnityEngine;

public class Explosion : MonoBehaviour
{
    [SerializeField] private float explosionRadius = 5f;
    [SerializeField] int damage = 3;
    void Start()
    {
        Explode();
    }

    void OnDrawGizmos()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, explosionRadius);
    }

    void Explode()
    {
        HashSet<Vehicle> damagedVehicles = new HashSet<Vehicle>();
        bool playerDone = false;
        Collider[] hitColliders = Physics.OverlapSphere(transform.position, explosionRadius);
        foreach (Collider hitCollider in hitColliders)
        {
            // Vehicles in the blast are damaged, except one that has just run the robot over.
            Vehicle vehicle = hitCollider.GetComponentInParent<Vehicle>();
            if (vehicle)
            {
                if (damagedVehicles.Add(vehicle) && !vehicle.JustRammed) vehicle.TakeBlastDamage(damage, transform.position, explosionRadius);
                continue;
            }

            if (playerDone) continue;
            PlayerHealth playerHealth = hitCollider.GetComponent<PlayerHealth>();
            if (!playerHealth) continue;
            playerDone = true;

            // A vehicle shields its riders: it takes the blast instead.
            if (playerHealth.InVehicle) continue;

            playerHealth.TakeBlastDamage(damage, transform.position);
        }
    }
}
