using UnityEngine;

namespace Showtime7.Player
{
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider), typeof(PlayerAgent))]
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
        private PlayerAgent _agent;
        private bool _isSprinting;

        private bool _hasVelocityOverride;
        private Vector3 _overrideVelocity;
        private float _overrideTimer;

        private bool _hasFacingOverride;
        private Vector3 _facingOverrideDir;

        public Vector3 MoveDirection { get; private set; }
        public bool IsMoving => MoveDirection.sqrMagnitude > 0.01f;
        public bool IsSprinting => _isSprinting && IsMoving;
        public float CurrentHorizontalSpeed => new Vector3(_rb.linearVelocity.x, 0f, _rb.linearVelocity.z).magnitude;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _agent = GetComponent<PlayerAgent>();

            // Congela a rotação física para a cápsula nunca tombar ao colidir com a bola ou paredes
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }

        private void Update()
        {
            if (_agent.IsStunned)
            {
                MoveDirection = Vector3.zero;
                _isSprinting = false;
                return;
            }

            Vector2 moveInput = _agent.MoveInput;
            _isSprinting = _agent.SprintHeld;

            Vector3 rawDir = new Vector3(moveInput.x, 0f, moveInput.y);
            MoveDirection = rawDir.sqrMagnitude > 1f ? rawDir.normalized : rawDir;
        }

        private void FixedUpdate()
        {
            if (_hasVelocityOverride)
            {
                ApplyVelocityOverride();
                return;
            }

            ApplyMovement();
            ApplyRotation();
        }

        public void SetVelocityOverride(Vector3 horizontalVelocity, float duration)
        {
            _overrideVelocity = new Vector3(horizontalVelocity.x, 0f, horizontalVelocity.z);
            _overrideTimer = Mathf.Max(0f, duration);
            _hasVelocityOverride = _overrideTimer > 0f;
        }

        public void ClearVelocityOverride()
        {
            _hasVelocityOverride = false;
            _overrideTimer = 0f;
        }

        public void SetFacingOverride(Vector3 worldDirection)
        {
            worldDirection.y = 0f;
            if (worldDirection.sqrMagnitude < 0.001f) return;

            _facingOverrideDir = worldDirection.normalized;
            _hasFacingOverride = true;
        }

        public void ClearFacingOverride()
        {
            _hasFacingOverride = false;
        }

        public void ResetPosition(Vector3 targetPosition, Quaternion targetRotation)
        {
            ClearVelocityOverride();
            _agent.ClearStun();
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.position = targetPosition;
            _rb.rotation = targetRotation;
            transform.SetPositionAndRotation(targetPosition, targetRotation);
        }

        private void ApplyVelocityOverride()
        {
            _overrideTimer -= Time.fixedDeltaTime;
            if (_overrideTimer <= 0f)
            {
                _hasVelocityOverride = false;
                return;
            }

            Vector3 currentVel = _rb.linearVelocity;
            _rb.linearVelocity = new Vector3(_overrideVelocity.x, currentVel.y, _overrideVelocity.z);

            if (_overrideVelocity.sqrMagnitude > 0.01f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(_overrideVelocity.normalized, Vector3.up);
                Quaternion nextRotation = Quaternion.RotateTowards(
                    _rb.rotation,
                    targetRotation,
                    turnSpeed * 1.6f * Time.fixedDeltaTime
                );
                _rb.MoveRotation(nextRotation);
            }
        }

        private void ApplyMovement()
        {
            float targetSpeed = _isSprinting ? sprintSpeed : runSpeed;
            Vector3 targetHorizontalVel = MoveDirection * targetSpeed;

            Vector3 currentVel = _rb.linearVelocity;
            Vector3 currentHorizontalVel = new Vector3(currentVel.x, 0f, currentVel.z);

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
            if (_hasFacingOverride)
            {
                Quaternion forcedRotation = Quaternion.LookRotation(_facingOverrideDir, Vector3.up);
                Quaternion nextForced = Quaternion.RotateTowards(
                    _rb.rotation,
                    forcedRotation,
                    turnSpeed * 1.5f * Time.fixedDeltaTime
                );
                _rb.MoveRotation(nextForced);
                return;
            }

            if (!IsMoving) return;

            Quaternion targetRotation = Quaternion.LookRotation(MoveDirection, Vector3.up);
            Quaternion nextRotation = Quaternion.RotateTowards(
                _rb.rotation,
                targetRotation,
                turnSpeed * Time.fixedDeltaTime
            );

            _rb.MoveRotation(nextRotation);
        }
    }
}