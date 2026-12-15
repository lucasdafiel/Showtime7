using System;
using UnityEngine;
using Showtime7.Ball;

namespace Showtime7.Player
{
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerMovement), typeof(CapsuleCollider))]
    public class PlayerBallControl : MonoBehaviour
    {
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

        private PlayerAgent _agent;
        private PlayerMovement _movement;
        private CapsuleCollider _collider;

        private BallController _currentBall;
        private float _pickupCooldownTimer;
        private bool _isChargingShoot;
        private float _chargeTimer;

        private float _baseDribbleLocalY;
        private Vector3 _skillDribbleOffset;

        private readonly Collider[] _ballHits = new Collider[2];

        public bool HasBall => _currentBall != null && _currentBall.CurrentOwner == transform;
        public BallController CurrentBall => HasBall ? _currentBall : null;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _movement = GetComponent<PlayerMovement>();
            _collider = GetComponent<CapsuleCollider>();

            if (ballLayer.value == 0)
            {
                ballLayer = LayerMask.GetMask("Ball");
            }

            if (dribblePoint != null)
            {
                _baseDribbleLocalY = dribblePoint.localPosition.y;
            }

            UpdateChargeVisual(0f);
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
                ClearSkillDribbleOffset();
                ResetShootCharge();
                return;
            }

            UpdateDribbleOffset();

            if (!_agent.IsStunned)
            {
                HandleBallActions();
            }
        }

        private void FixedUpdate()
        {
            if (HasBall || _pickupCooldownTimer > 0f || _agent.IsStunned) return;

            TryPickupNearbyBall();
        }

        public bool ForceTakeBall(BallController ball)
        {
            if (ball == null) return false;

            if (ball.TryClaimPossession(transform, dribblePoint, _collider, _agent.Team))
            {
                _currentBall = ball;
                _pickupCooldownTimer = 0f;
                return true;
            }

            return false;
        }

        public void NotifyPossessionStolen(float recoveryCooldown)
        {
            _currentBall = null;
            ResetShootCharge();
            ClearSkillDribbleOffset();
            _pickupCooldownTimer = Mathf.Max(_pickupCooldownTimer, recoveryCooldown);
        }

        public void SetSkillDribbleOffset(Vector3 localOffset)
        {
            _skillDribbleOffset = localOffset;
        }

        public void ClearSkillDribbleOffset()
        {
            _skillDribbleOffset = Vector3.zero;
        }

        public void LaunchBallFromSkill(Vector3 direction, float force, float customPickupCooldown)
        {
            if (!HasBall) return;

            ResetShootCharge();
            ClearSkillDribbleOffset();

            _currentBall.ReleaseAndKick(direction, force);
            _currentBall = null;
            _pickupCooldownTimer = Mathf.Max(pickupCooldown, customPickupCooldown);
        }

        private void TryPickupNearbyBall()
        {
            int hitCount = Physics.OverlapSphereNonAlloc(transform.position, pickupRadius, _ballHits, ballLayer);

            for (int i = 0; i < hitCount; i++)
            {
                if (!_ballHits[i].TryGetComponent(out BallController ball)) continue;
                if (ball.HasOwner) continue;
                if (ball.transform.position.y > maxPickupHeight) continue;

                if (ball.TryClaimPossession(transform, dribblePoint, _collider, _agent.Team))
                {
                    _currentBall = ball;
                    break;
                }
            }
        }

        private void UpdateDribbleOffset()
        {
            if (dribblePoint == null) return;

            float baseZ = _movement.IsSprinting ? dribbleOffsetSprint : dribbleOffsetJog;
            Vector3 targetLocalPos = new Vector3(
                _skillDribbleOffset.x,
                _baseDribbleLocalY + _skillDribbleOffset.y,
                baseZ + _skillDribbleOffset.z
            );

            float lerpSpeed = _skillDribbleOffset.sqrMagnitude > 0.001f ? 28f : 12f;
            dribblePoint.localPosition = Vector3.Lerp(dribblePoint.localPosition, targetLocalPos, lerpSpeed * Time.deltaTime);
        }

        private void HandleBallActions()
        {
            if (_agent.PassPressed)
            {
                ExecutePass();
                return;
            }

            if (_agent.ShootHeld)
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
            ClearSkillDribbleOffset();

            Vector3 aimDir = GetAimDirection();
            aimDir.y = passLift;

            _currentBall.ReleaseAndKick(aimDir, passForce);
            _currentBall = null;
            _pickupCooldownTimer = pickupCooldown;
        }

        private void ExecuteShoot(float chargeRatio)
        {
            ClearSkillDribbleOffset();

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