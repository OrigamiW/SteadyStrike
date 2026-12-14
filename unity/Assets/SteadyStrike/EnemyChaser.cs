using UnityEngine;

public class EnemyChaser : MonoBehaviour
{
    [Header("Target")]
    public Transform target;

    [Header("Move")]
    public float moveSpeed = 4f;
    public float stopDistance = 3f;
    public bool chaseOnXZ = true;

    [Header("Rotate")]
    public bool faceTarget = true;
    public float rotateSpeed = 720f;  // Degrees per second.

    void Update()
    {
        if (target == null) return;

        Vector3 to = target.position - transform.position;

        // Ignore height differences when following a target on the ground.
        if (chaseOnXZ) to.y = 0f;

        float dist = to.magnitude;

        if (dist <= stopDistance) return;

        Vector3 dir = to / dist;

        transform.position += dir * moveSpeed * Time.deltaTime;

        if (faceTarget && dir.sqrMagnitude > 0.00001f)
        {
            Quaternion want = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, want, rotateSpeed * Time.deltaTime);
        }
    }
}
