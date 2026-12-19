using System.Collections.Generic;
using UnityEngine;

public static class AreaDamage
{
    // Damages every enemy (and optionally the player) inside the radius once. A blast that can
    // hurt the player can also hurt vehicles; a vehicle shields the player riding in it.
    public static void Apply(Vector3 center, float radius, int damage, bool damagesPlayer)
    {
        HashSet<EnemyHealth> damagedEnemies = new HashSet<EnemyHealth>();
        HashSet<Vehicle> damagedVehicles = new HashSet<Vehicle>();
        bool playerDamaged = false;

        foreach (Collider hitCollider in Physics.OverlapSphere(center, radius, ~0, QueryTriggerInteraction.Collide))
        {
            EnemyHealth enemyHealth = hitCollider.GetComponentInParent<EnemyHealth>();
            if (enemyHealth && damagedEnemies.Add(enemyHealth))
            {
                enemyHealth.TakeDamage(damage);
            }

            if (!damagesPlayer) continue;

            Vehicle vehicle = hitCollider.GetComponentInParent<Vehicle>();
            if (vehicle && damagedVehicles.Add(vehicle))
            {
                vehicle.TakeBlastDamage(damage, center, radius);
            }

            if (playerDamaged) continue;

            PlayerHealth playerHealth = hitCollider.GetComponentInParent<PlayerHealth>();
            if (playerHealth)
            {
                if (!playerHealth.InVehicle) playerHealth.TakeBlastDamage(damage, center);
                playerDamaged = true;
            }
        }
    }
}
