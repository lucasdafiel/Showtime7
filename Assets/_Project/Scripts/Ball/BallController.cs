using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Showtime7.Ball
{
    [RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
    public class BallController : MonoBehaviour
    {
        // Evento desacoplado para futuros sistemas (Modo Flow e Trunfo Gol de Placa)
        public event Action<Vector3> OnWallBounce;

        [Header("Física Arcade")]
        [SerializeField] private float maxSpeed = 28f;
        [SerializeField] private float groundExtraDrag = 1.2f;
        [SerializeField] private float wallBounceBoost = 1.05f;
        [SerializeField] private float maxBounceVerticalSpeed = 6f;

        [Header("Detecção")]
        [SerializeField] private LayerMask wallLayer;
        [SerializeField] private LayerMask groundLayer;
        [SerializeField] private float groundCheckDistance = 0.3f;

        [Header("Debug Temporário (Testes no Play Mode)")]
        [SerializeField] private bool enableDebugKick = true;
        [SerializeField] private float debugKickForce = 18f;

        private Rigidbody _rb;
        private bool _isGrounded;

        public Vector3 Velocity => _rb.linearVelocity;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            // ContinuousDynamic impede que chutes rápidos atravessem paredes finas entre frames físicos
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private void Update()
        {
            if (!enableDebugKick || Keyboard.current == null) return;

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                TestDiagonalKick();
            }
        }

        private void FixedUpdate()
        {
            CheckGrounded();
            ApplyGroundFriction();
            ClampMaxSpeed();
        }

        public void Kick(Vector3 direction, float force)
        {
            if (direction.sqrMagnitude < 0.001f) return;

            // Impulse aplica variação instantânea de velocidade considerando a massa da bola
            _rb.AddForce(direction.normalized * force, ForceMode.Impulse);
            ClampMaxSpeed();
        }

        [ContextMenu("Testar Chute Diagonal")]
        public void TestDiagonalKick()
        {
            Vector3 randomDir = new Vector3(
                UnityEngine.Random.Range(-1f, 1f),
                0.15f,
                UnityEngine.Random.Range(-1f, 1f)
            );
            Kick(randomDir, debugKickForce);
        }

        private void CheckGrounded()
        {
            _isGrounded = Physics.Raycast(transform.position, Vector3.down, groundCheckDistance, groundLayer);
        }

        private void ApplyGroundFriction()
        {
            if (!_isGrounded) return;

            // Fricção aplicada só no plano XZ para a bola frear no sintético sem matar quiques verticais
            Vector3 vel = _rb.linearVelocity;
            Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);
            horizontalVel = Vector3.Lerp(horizontalVel, Vector3.zero, groundExtraDrag * Time.fixedDeltaTime);
            _rb.linearVelocity = new Vector3(horizontalVel.x, vel.y, horizontalVel.z);
        }

        private void ClampMaxSpeed()
        {
            if (_rb.linearVelocity.magnitude > maxSpeed)
            {
                _rb.linearVelocity = _rb.linearVelocity.normalized * maxSpeed;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            // Bitmask verifica se a Layer atingida pertence à wallLayer configurada no Inspector
            if ((wallLayer.value & (1 << collision.gameObject.layer)) == 0) return;

            Vector3 vel = _rb.linearVelocity;

            // Mantém a tabela viva e limita a altura do rebote para não perder jogabilidade
            vel.x *= wallBounceBoost;
            vel.z *= wallBounceBoost;
            vel.y = Mathf.Min(vel.y, maxBounceVerticalSpeed);

            _rb.linearVelocity = vel;
            ClampMaxSpeed();

            Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            OnWallBounce?.Invoke(hitPoint);
        }
    }
}