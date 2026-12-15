using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Showtime7.Ball
{
    [RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
    public class BallController : MonoBehaviour
    {
        // Eventos desacoplados para Modo Flow, Gol de Placa, Bola Dourada e Shot Clock
        public event Action<Vector3> OnWallBounce;
        public event Action<Transform, Transform> OnPossessionChanged;

        [Header("Física Arcade")]
        [SerializeField] private float maxSpeed = 28f;
        [SerializeField] private float groundExtraDrag = 1.2f;
        [SerializeField] private float wallBounceBoost = 1.0f;
        [SerializeField] private float maxBounceVerticalSpeed = 4f;

        [Header("Condução (Street Ball Control)")]
        [SerializeField] private float dribbleFollowSpeed = 22f;
        [SerializeField] private float maxDribblePullSpeed = 16f;
        [SerializeField] private float maxDribbleBreakDistance = 2.2f;

        [Header("Detecção")]
        [SerializeField] private LayerMask wallLayer;
        [SerializeField] private LayerMask groundLayer;
        [SerializeField] private float groundCheckDistance = 0.3f;

        [Header("Debug Temporário")]
        [SerializeField] private bool enableDebugKick = false;
        [SerializeField] private float debugKickForce = 18f;

        private Rigidbody _rb;
        private SphereCollider _sphereCollider;
        private bool _isGrounded;

        private Transform _dribblePoint;
        private Collider _ownerCollider;
        private float _worldRadius;

        public Vector3 Velocity => _rb.linearVelocity;
        public Transform CurrentOwner { get; private set; }
        public bool HasOwner => CurrentOwner != null;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _sphereCollider = GetComponent<SphereCollider>();
            _worldRadius = _sphereCollider.radius * transform.lossyScale.x;

            // ContinuousDynamic impede que chutes rápidos atravessem paredes entre frames físicos
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private void Update()
        {
            if (!enableDebugKick || HasOwner || Keyboard.current == null) return;

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                TestDiagonalKick();
            }
        }

        private void FixedUpdate()
        {
            if (HasOwner)
            {
                UpdateDribbleFollow();
                return;
            }

            CheckGrounded();
            ApplyGroundFriction();
            ClampMaxSpeed();
        }

        public bool TryClaimPossession(Transform newOwner, Transform dribblePoint, Collider ownerCollider)
        {
            if (HasOwner && CurrentOwner == newOwner) return true;

            Transform previousOwner = CurrentOwner;
            ClearOwnerCollisionIgnore();

            CurrentOwner = newOwner;
            _dribblePoint = dribblePoint;
            _ownerCollider = ownerCollider;

            // Ignora colisão só com o dono atual para a cápsula não chutar a bola sem querer ao girar
            if (_ownerCollider != null)
            {
                Physics.IgnoreCollision(_sphereCollider, _ownerCollider, true);
            }

            OnPossessionChanged?.Invoke(previousOwner, CurrentOwner);
            return true;
        }

        public void ReleasePossession()
        {
            if (!HasOwner) return;

            Transform previousOwner = CurrentOwner;
            ClearOwnerCollisionIgnore();

            CurrentOwner = null;
            _dribblePoint = null;
            _ownerCollider = null;

            OnPossessionChanged?.Invoke(previousOwner, null);
        }

        public void ReleaseAndKick(Vector3 direction, float force)
        {
            ReleasePossession();

            // Zera a velocidade residual da condução para o passe/chute sair limpo na direção exata
            _rb.linearVelocity = Vector3.zero;
            Kick(direction, force);
        }

        public void Kick(Vector3 direction, float force)
        {
            if (direction.sqrMagnitude < 0.001f) return;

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

        private void UpdateDribbleFollow()
        {
            if (_dribblePoint == null)
            {
                ReleasePossession();
                return;
            }

            Vector3 targetPos = new Vector3(_dribblePoint.position.x, _worldRadius, _dribblePoint.position.z);
            Vector3 toTarget = targetPos - _rb.position;

            // Se a bola travar atrás de uma parede e se afastar demais, solta a posse em vez de atravessar
            Vector2 flatDelta = new Vector2(toTarget.x, toTarget.z);
            if (flatDelta.magnitude > maxDribbleBreakDistance)
            {
                ReleasePossession();
                return;
            }

            Vector3 desiredVelocity = toTarget * dribbleFollowSpeed;
            if (desiredVelocity.magnitude > maxDribblePullSpeed)
            {
                desiredVelocity = desiredVelocity.normalized * maxDribblePullSpeed;
            }

            _rb.linearVelocity = desiredVelocity;
        }

        private void ClearOwnerCollisionIgnore()
        {
            if (_ownerCollider != null && _sphereCollider != null)
            {
                Physics.IgnoreCollision(_sphereCollider, _ownerCollider, false);
            }
        }

        private void CheckGrounded()
        {
            _isGrounded = Physics.Raycast(transform.position, Vector3.down, groundCheckDistance, groundLayer);
        }

        private void ApplyGroundFriction()
        {
            if (!_isGrounded) return;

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
            // Só conta tabela real na parede quando a bola está livre (passe ou chute)
            if (HasOwner) return;
            if ((wallLayer.value & (1 << collision.gameObject.layer)) == 0) return;

            Vector3 vel = _rb.linearVelocity;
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