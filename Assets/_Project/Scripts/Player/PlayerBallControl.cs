using System;
using UnityEngine;
using Showtime7.Ball;
using Showtime7.Input;

namespace Showtime7.Player
{
    [RequireComponent(typeof(PlayerMovement), typeof(CapsuleCollider))]
    public class PlayerBallControl : MonoBehaviour
    {
        // Evento pronto para alimentar a barra de força na HUD (Marco 3)
        public event Action<float> OnShootChargeChanged;

        [Header("Referências")]
        [SerializeField] private Transform dribblePoint;
        [SerializeField] private LayerMask ballLayer;
        [SerializeField] private Transform chargeBarFill;

        [Header("Domínio e Condução")]
        [SerializeField] private float pickupRadius = 1.15f;
        [SerializeField] private float maxPickupHeight = 1.2f;
        [SerializeField] private float pickupCooldown = 0.25f;
        [SerializeField] private float dribbleOffsetJog = 1.05f;
        [SerializeField] private float dribbleOffsetSprint = 1.35f;

        [Header("Passe")]
        [SerializeField] private float passForce = 12f;
        [SerializeField] private float passLift = 0.03f;

        [Header("Chute com Barra de Força")]
        [SerializeField] private float minShootForce = 14f;
        [SerializeField] private float maxShootForce = 26f;
        [SerializeField] private float maxChargeTime = 0.7f;
        [SerializeField] private float minShootLift = 0.08f;
        [SerializeField] private float maxShootLift = 0.30f;

        private PlayerMovement _movement;
        private CapsuleCollider _collider;
        private Showtime7InputActions _input;

        private BallController _currentBall;
        private float _pickupCooldownTimer;
        private bool _isChargingShoot;
        private float _chargeTimer;

        // Buffer reutilizável evita alocação de memória a cada frame no OverlapSphere
        private readonly Collider[] _ballHits = new Collider[2];

        public bool HasBall => _currentBall != null && _currentBall.CurrentOwner == transform;

        private void Awake()
        {
            _movement = GetComponent<PlayerMovement>();
            _collider = GetComponent<CapsuleCollider>();
            _input = new Showtime7InputActions();

            UpdateChargeVisual(0f);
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
            if (_pickupCooldownTimer > 0f)
            {
                _pickupCooldownTimer -= Time.deltaTime;
            }

            if (!HasBall)
            {
                _currentBall = null;
                ResetShootCharge();
                return;
            }

            UpdateDribbleOffset();
            HandleBallActions();
        }

        private void FixedUpdate()
        {
            if (HasBall || _pickupCooldownTimer > 0f) return;

            TryPickupNearbyBall();
        }

        private void TryPickupNearbyBall()
        {
            int hitCount = Physics.OverlapSphereNonAlloc(transform.position, pickupRadius, _ballHits, ballLayer);

            for (int i = 0; i < hitCount; i++)
            {
                if (!_ballHits[i].TryGetComponent(out BallController ball)) continue;
                if (ball.HasOwner) continue;
                if (ball.transform.position.y > maxPickupHeight) continue;

                if (ball.TryClaimPossession(transform, dribblePoint, _collider))
                {
                    _currentBall = ball;
                    break;
                }
            }
        }

        private void UpdateDribbleOffset()
        {
            if (dribblePoint == null) return;

            // Adiantamento leve da bola durante o sprint reforça a sensação de corrida com bola
            float targetZ = _movement.IsSprinting ? dribbleOffsetSprint : dribbleOffsetJog;
            Vector3 localPos = dribblePoint.localPosition;
            localPos.z = Mathf.Lerp(localPos.z, targetZ, 12f * Time.deltaTime);
            dribblePoint.localPosition = localPos;
        }

        private void HandleBallActions()
        {
            if (_input.Gameplay.Pass.WasPressedThisFrame())
            {
                ExecutePass();
                return;
            }

            if (_input.Gameplay.Shoot.IsPressed())
            {
                _isChargingShoot = true;
                _chargeTimer = Mathf.Min(_chargeTimer + Time.deltaTime, maxChargeTime);
                UpdateChargeVisual(_chargeTimer / maxChargeTime);
            }
            else if (_isChargingShoot)
            {
                float chargeRatio = Mathf.Clamp01(_chargeTimer / maxChargeTime);
                ExecuteShoot(chargeRatio);
                ResetShootCharge();
            }
        }

        private void ExecutePass()
        {
            ResetShootCharge();
            Vector3 aimDir = GetAimDirection();
            aimDir.y = passLift;

            _currentBall.ReleaseAndKick(aimDir, passForce);
            _currentBall = null;
            _pickupCooldownTimer = pickupCooldown;
        }

        private void ExecuteShoot(float chargeRatio)
        {
            Vector3 aimDir = GetAimDirection();
            aimDir.y = Mathf.Lerp(minShootLift, maxShootLift, chargeRatio);

            float force = Mathf.Lerp(minShootForce, maxShootForce, chargeRatio);

            _currentBall.ReleaseAndKick(aimDir, force);
            _currentBall = null;
            _pickupCooldownTimer = pickupCooldown;
        }

        private Vector3 GetAimDirection()
        {
            return _movement.IsMoving ? _movement.MoveDirection : transform.forward;
        }

        private void ResetShootCharge()
        {
            if (!_isChargingShoot && _chargeTimer <= 0f) return;

            _isChargingShoot = false;
            _chargeTimer = 0f;
            UpdateChargeVisual(0f);
        }

        private void UpdateChargeVisual(float normalizedCharge)
        {
            OnShootChargeChanged?.Invoke(normalizedCharge);

            if (chargeBarFill == null) return;

            bool showBar = normalizedCharge > 0.01f;
            chargeBarFill.gameObject.SetActive(showBar);

            if (showBar)
            {
                Vector3 scale = chargeBarFill.localScale;
                scale.x = normalizedCharge * 1.2f;
                chargeBarFill.localScale = scale;
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.position, pickupRadius);
        }
    }
}