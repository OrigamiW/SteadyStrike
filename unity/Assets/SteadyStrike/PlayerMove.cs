using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class PlayerMove : MonoBehaviour
{
    [Header("Movement")]
    public float speed = 6f;
    public float gravity = -9.81f;

    [Header("Camera")]
    public float mouseSensitivity = 2f;
    public Camera cam;

    [Header("Attack")]
    public float attackRange = 30f;
    public float attackDamage = 25f;

    private CharacterController controller;
    private float verticalVelocity;
    private float pitch = 0f;

    void Awake()
    {
        controller = GetComponent<CharacterController>();

        if (cam == null)
        {
            cam = GetComponentInChildren<Camera>();
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void Update()
    {
        HandleMove();
        HandleLook();
        HandleAttack();
    }

    void HandleMove()
    {
        float h = Input.GetAxisRaw("Horizontal");
        float v = Input.GetAxisRaw("Vertical");

        Vector3 move = transform.right * h + transform.forward * v;
        if (move.sqrMagnitude > 1f)
            move.Normalize();

        if (controller.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -2f;
        }
        verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = move * speed;
        velocity.y = verticalVelocity;

        controller.Move(velocity * Time.deltaTime);
    }

    void HandleLook()
    {
        float mouseX = Input.GetAxis("Mouse X") * mouseSensitivity;
        float mouseY = Input.GetAxis("Mouse Y") * mouseSensitivity;

        // Apply yaw to the player and pitch only to the camera.
        transform.Rotate(Vector3.up * mouseX);

        pitch -= mouseY;
        pitch = Mathf.Clamp(pitch, -80f, 80f);

        if (cam != null)
        {
            cam.transform.localEulerAngles = new Vector3(pitch, 0f, 0f);
        }
    }

    void HandleAttack()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0f));
        RaycastHit hit;

        if (Physics.Raycast(ray, out hit, attackRange))
        {
            // A collider may belong to a child of the object that tracks health.
            EnemyHealth hp = hit.collider.GetComponentInParent<EnemyHealth>();
            if (hp != null)
            {
                hp.TakeDamage(attackDamage);
            }
        }
    }
}
