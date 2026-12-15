using UnityEngine;
using Showtime7.Input;

namespace Showtime7.Player
{
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public class PlayerMovement : MonoBehaviour
    {
        [Header("Velocidade")]
        [SerializeField] private float runSpeed = 7.0f;
        [SerializeField] private float sprintSpeed = 10.0f;

        [Header("Resposta Arcade")]
        [SerializeField] private float acceleration = 45f;
        [SerializeField] private float deceleration = 55f;
        [SerializeField] private float turnSpeed = 720f;

        private Rigidbody _rb;
        private Showtime7InputActions _input;
        private Vector2 _moveInput;
        private bool _isSprinting;

        // Propriedades expostas para a Etapa 1.3 (condução/chute) e futuras animações
        public Vector3 MoveDirection { get; private set; }
        public bool IsMoving => MoveDirection.sqrMagnitude > 0.01f;
        public bool IsSprinting => _isSprinting && IsMoving;
        public float CurrentHorizontalSpeed => new Vector3(_rb.linearVelocity.x, 0f, _rb.linearVelocity.z).magnitude;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _input = new Showtime7InputActions();

            // Congela a rotação física para a cápsula nunca tombar ao colidir com a bola ou paredes
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }

        private void OnEnable()
        {
            _input.Gameplay.Enable();
        }

        private void OnDisable()
        {
            _input.Gameplay.Disable();
        }

        private void OnDestroy()
        {
            _input.Dispose();
        }

        private void Update()
        {
            _moveInput = _input.Gameplay.Move.ReadValue<Vector2>();
            _isSprinting = _input.Gameplay.Sprint.IsPressed();

            // Mapeamento direto no plano XZ para combinar com a câmera fixa lateral da arena
            Vector3 rawDir = new Vector3(_moveInput.x, 0f, _moveInput.y);
            MoveDirection = rawDir.sqrMagnitude > 1f ? rawDir.normalized : rawDir;
        }

        private void FixedUpdate()
        {
            ApplyMovement();
            ApplyRotation();
        }

        private void ApplyMovement()
        {
            float targetSpeed = _isSprinting ? sprintSpeed : runSpeed;
            Vector3 targetHorizontalVel = MoveDirection * targetSpeed;

            Vector3 currentVel = _rb.linearVelocity;
            Vector3 currentHorizontalVel = new Vector3(currentVel.x, 0f, currentVel.z);

            // Desaceleração mais alta que a aceleração garante cortes secos no estilo futebol de rua
            float rate = IsMoving ? acceleration : deceleration;
            Vector3 nextHorizontalVel = Vector3.MoveTowards(
                currentHorizontalVel,
                targetHorizontalVel,
                rate * Time.fixedDeltaTime
            );

            _rb.linearVelocity = new Vector3(nextHorizontalVel.x, currentVel.y, nextHorizontalVel.z);
        }

        private void ApplyRotation()
        {
            if (!IsMoving) return;

            Quaternion targetRotation = Quaternion.LookRotation(MoveDirection, Vector3.up);
            Quaternion nextRotation = Quaternion.RotateTowards(
                _rb.rotation,
                targetRotation,
                turnSpeed * Time.fixedDeltaTime
            );

            _rb.MoveRotation(nextRotation);
        }

        public void ResetPosition(Vector3 targetPosition, Quaternion targetRotation)
        {
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.position = targetPosition;
            _rb.rotation = targetRotation;
            transform.SetPositionAndRotation(targetPosition, targetRotation);
        }
    }
}