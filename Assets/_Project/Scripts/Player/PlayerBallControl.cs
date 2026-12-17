using System;
using UnityEngine;
using Showtime7.Ball;
using Showtime7.Core;

namespace Showtime7.Player
{
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerMovement), typeof(CapsuleCollider))]
    public class PlayerBallControl : MonoBehaviour
    {
        public event Action<float> OnShootChargeChanged;
        public event Action<float> OnDribbleFootTouch;

        [Header("Referências")]
        [SerializeField] private Transform dribblePoint;
        [SerializeField] private LayerMask ballLayer;
        [SerializeField] private LayerMask playerLayer;
        [SerializeField] private Transform chargeBarFill;

        [Header("Domínio e Interceptação")]
        [SerializeField] private float pickupRadius = 1.15f;
        [SerializeField] private float maxPickupHeight = 1.2f;
        [SerializeField] private float pickupCooldown = 0.25f;
        [SerializeField] private float maxCleanInterceptSpeed = 14.5f;
        [SerializeField] private float exposedBallStealOwnerDistance = 1.10f;
        [SerializeField] private float stealAdvantageMargin = 0.12f;
        [SerializeField] private float exposedStealVictimCooldown = 0.35f;

        [Header("Condução Física por Distância Alvo")]
        [Tooltip("Distância mínima (m) mantida entre o centro do atleta e a bola (impede atravessar o corpo).")]
        [SerializeField] private float minBodyClearance = 0.58f;
        [Tooltip("Raio máximo (m) em que o pé alcança a bola para aplicar o próximo toque.")]
        [SerializeField] private float footReachRadius = 1.55f;
        [SerializeField] private float maxTouchHeight = 1.1f;

        [Tooltip("Distância à frente (m) que a bola deve ocupar no fim da passada em trote.")]
        [SerializeField] private float jogTargetLead = 0.85f;
        [Tooltip("Distância à frente (m) que a bola adianta na arrancada em sprint.")]
        [SerializeField] private float sprintTargetLead = 1.38f;
        [Tooltip("Distância curta (m) em cortes/mudanças bruscas de direção.")]
        [SerializeField] private float cutTargetLead = 0.72f;

        [SerializeField] private float jogTouchInterval = 0.22f;
        [SerializeField] private float sprintTouchInterval = 0.29f;
        [SerializeField] private float cutTouchInterval = 0.13f;

        [Tooltip("Teto de velocidade extra (m/s) acima da corrida para a bola nunca disparar longe.")]
        [SerializeField] private float jogMaxAheadBonus = 1.55f;
        [SerializeField] private float sprintMaxAheadBonus = 2.60f;
        [SerializeField] private float cutMaxAheadBonus = 1.05f;

        [SerializeField] private float idleTrapDistance = 0.72f;
        [SerializeField] private float idleTrapSpeedThreshold = 0.30f;

        [Header("Offsets de Controle Guiado (Goleiro e Dribles Base)")]
        [SerializeField] private float dribbleOffsetJog = 1.05f;
        [SerializeField] private float dribbleOffsetSprint = 1.35f;

        [Header("Passe e Assistência")]
        [SerializeField] private float passForce = 13.5f;
        [SerializeField] private float passLift = 0.03f;
        [SerializeField] private float passAssistMaxRange = 30f;
        [SerializeField] private float passAssistMaxAngle = 45f;
        [SerializeField] private float minAssistedPassForce = 8.0f;
        [SerializeField] private float maxAssistedPassForce = 17.5f;

        [Header("Chute com Barra de Força")]
        [SerializeField] private float minShootForce = 14f;
        [SerializeField] private float maxShootForce = 26f;
        [SerializeField] private float maxChargeTime = 0.7f;
        [SerializeField] private float minShootLift = 0.08f;
        [SerializeField] private float maxShootLift = 0.30f;

        private PlayerAgent _agent;
        private PlayerMovement _movement;
        private PlayerSkillMoves _skillMoves;
        private CapsuleCollider _collider;
        private Rigidbody _rb;

        private BallController _currentBall;
        private float _pickupCooldownTimer;
        private float _touchCooldownTimer;
        private bool _isChargingShoot;
        private float _chargeTimer;

        private float _baseDribbleLocalY;
        private Vector3 _skillDribbleOffset;
        private float _preferredSideSign = 1f;

        private readonly Collider[] _ballHits = new Collider[2];
        private readonly Collider[] _teammateHits = new Collider[14];

        public bool HasBall => _currentBall != null && _currentBall.CurrentOwner == transform;
        public BallController CurrentBall => HasBall ? _currentBall : null;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _movement = GetComponent<PlayerMovement>();
            _skillMoves = GetComponent<PlayerSkillMoves>();
            _collider = GetComponent<CapsuleCollider>();
            _rb = GetComponent<Rigidbody>();

            if (ballLayer.value == 0) ballLayer = LayerMask.GetMask("Ball");
            if (playerLayer.value == 0) playerLayer = LayerMask.GetMask("Player");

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

            bool isPerformingSkill = _skillMoves != null && _skillMoves.IsEvadingTackle;
            bool useGuidedMode = _agent.IsGoalkeeper || _skillDribbleOffset.sqrMagnitude > 0.001f;

            _currentBall.SetOwnerProtected(_agent.IsGoalkeeper || isPerformingSkill);
            _currentBall.SetGuidedControl(useGuidedMode);

            if (useGuidedMode)
            {
                UpdateGuidedDribbleOffset();
            }

            if (!_agent.IsStunned)
            {
                HandleBallActions();
            }
        }

        private void FixedUpdate()
        {
            if (_touchCooldownTimer > 0f)
            {
                _touchCooldownTimer -= Time.fixedDeltaTime;
            }

            if (_agent.IsStunned) return;

            if (HasBall)
            {
                bool useGuidedMode = _agent.IsGoalkeeper || _skillDribbleOffset.sqrMagnitude > 0.001f;
                if (!useGuidedMode)
                {
                    EnforceBodyClearance();
                    UpdatePhysicalDribbleTouches();
                }

                return;
            }

            if (_pickupCooldownTimer <= 0f)
            {
                TryPickupNearbyBall();
            }
        }

        public bool ForceTakeBall(BallController ball)
        {
            if (ball == null) return false;

            if (ball.TryClaimPossession(transform, dribblePoint, _collider, _agent.Team))
            {
                _currentBall = ball;
                _pickupCooldownTimer = 0f;

                if (_agent.IsGoalkeeper)
                {
                    _currentBall.SetGuidedControl(true);
                    _currentBall.SetOwnerProtected(true);
                }
                else
                {
                    ApplyFirstTouchOnClaim(ball);
                }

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
            _touchCooldownTimer = 0f;
        }

        public void SetSkillDribbleOffset(Vector3 localOffset)
        {
            _skillDribbleOffset = localOffset;
            if (HasBall && _skillDribbleOffset.sqrMagnitude > 0.001f)
            {
                _currentBall.SetGuidedControl(true);
            }
        }

        public void ClearSkillDribbleOffset()
        {
            _skillDribbleOffset = Vector3.zero;
            if (HasBall && !_agent.IsGoalkeeper)
            {
                _currentBall.SetGuidedControl(false);
                _touchCooldownTimer = 0.06f;
            }
        }

        public void LaunchBallFromSkill(Vector3 direction, float force, float customPickupCooldown)
        {
            if (!HasBall) return;

            ResetShootCharge();
            ClearSkillDribbleOffset();

            _currentBall.ReleaseAndKick(direction, force);
            _currentBall = null;
            _pickupCooldownTimer = Mathf.Max(pickupCooldown, customPickupCooldown);
            _touchCooldownTimer = 0f;
        }

        private void TryPickupNearbyBall()
        {
            int hitCount = Physics.OverlapSphereNonAlloc(transform.position, pickupRadius, _ballHits, ballLayer);

            for (int i = 0; i < hitCount; i++)
            {
                if (!_ballHits[i].TryGetComponent(out BallController ball)) continue;
                if (ball.transform.position.y > maxPickupHeight) continue;

                if (!_agent.IsGoalkeeper
                    && ball.LastTouchTeam != TeamSide.None
                    && ball.LastTouchTeam != _agent.Team
                    && ball.Velocity.magnitude > maxCleanInterceptSpeed)
                {
                    continue;
                }

                if (ball.HasOwner)
                {
                    if (_agent.IsGoalkeeper || ball.CurrentOwner == transform || ball.CurrentOwnerTeam == _agent.Team || ball.IsOwnerProtected)
                    {
                        continue;
                    }

                    Vector3 ownerFlat = ball.CurrentOwner.position - ball.transform.position;
                    ownerFlat.y = 0f;
                    float ownerDist = ownerFlat.magnitude;
                    if (ownerDist < exposedBallStealOwnerDistance) continue;

                    Vector3 myFlat = transform.position - ball.transform.position;
                    myFlat.y = 0f;
                    float myDist = myFlat.magnitude;
                    if (myDist + stealAdvantageMargin >= ownerDist) continue;

                    if (ball.CurrentOwner.TryGetComponent(out PlayerBallControl prevControl))
                    {
                        prevControl.NotifyPossessionStolen(exposedStealVictimCooldown);
                    }

                    ball.ReleasePossession();
                }

                if (ball.TryClaimPossession(transform, dribblePoint, _collider, _agent.Team))
                {
                    _currentBall = ball;

                    if (_agent.IsGoalkeeper)
                    {
                        _currentBall.SetGuidedControl(true);
                        _currentBall.SetOwnerProtected(true);
                    }
                    else
                    {
                        ApplyFirstTouchOnClaim(ball);
                    }

                    break;
                }
            }
        }

        private void ApplyFirstTouchOnClaim(BallController ball)
        {
            Vector3 desiredDir = GetDesiredMoveDirection();
            float playerSpeed = GetHorizontalSpeed();

            if (desiredDir.sqrMagnitude > 0.01f)
            {
                float firstTouchSpeed = Mathf.Clamp(playerSpeed + 1.1f, 3.2f, _movement.IsSprinting ? 9.2f : 6.8f);
                ball.ApplyDribbleTouch(desiredDir * firstTouchSpeed, 0f, 0.16f);
                _touchCooldownTimer = 0.15f;
                OnDribbleFootTouch?.Invoke(0.5f);
            }
            else
            {
                ball.TrapBall(0.14f);
                _touchCooldownTimer = 0.12f;
                OnDribbleFootTouch?.Invoke(0.25f);
            }
        }

        private void EnforceBodyClearance()
        {
            if (_currentBall == null) return;

            Vector3 ballPos = _currentBall.transform.position;
            if (ballPos.y > maxTouchHeight) return;

            Vector3 playerPos = transform.position;
            Vector3 toBall = ballPos - playerPos;
            toBall.y = 0f;
            float flatDist = toBall.magnitude;

            if (flatDist >= minBodyClearance) return;

            Vector3 desiredDir = GetDesiredMoveDirection();
            Vector3 refDir = desiredDir.sqrMagnitude > 0.01f ? desiredDir : transform.forward;
            refDir.y = 0f;
            refDir = refDir.sqrMagnitude > 0.001f ? refDir.normalized : Vector3.forward;

            Vector3 rightDir = Vector3.Cross(Vector3.up, refDir).normalized;

            Vector3 pushDir;
            if (flatDist > 0.08f)
            {
                Vector3 radial = toBall / flatDist;
                float sideDot = Vector3.Dot(radial, rightDir);
                if (Mathf.Abs(sideDot) > 0.15f)
                {
                    _preferredSideSign = Mathf.Sign(sideDot);
                }

                // Se o atleta girou por cima da bola, envolve pelo lado externo do pé em vez de empurrar para trás
                if (Vector3.Dot(radial, refDir) < 0.2f)
                {
                    pushDir = (rightDir * _preferredSideSign * 0.72f + refDir * 0.68f).normalized;
                }
                else
                {
                    pushDir = radial;
                }
            }
            else
            {
                pushDir = (refDir * 0.85f + rightDir * _preferredSideSign * 0.35f).normalized;
            }

            Vector3 ownerFlatVel = _rb != null
                ? new Vector3(_rb.linearVelocity.x, 0f, _rb.linearVelocity.z)
                : Vector3.zero;

            _currentBall.ResolveOwnerBodyClearance(playerPos, pushDir, minBodyClearance, ownerFlatVel);
        }

        private void UpdatePhysicalDribbleTouches()
        {
            if (_currentBall == null) return;

            Vector3 ballPos = _currentBall.transform.position;
            if (ballPos.y > maxTouchHeight) return;

            Vector3 playerPos = transform.position;
            Vector3 toBall = ballPos - playerPos;
            toBall.y = 0f;
            float flatDist = toBall.magnitude;

            if (flatDist > footReachRadius) return;

            Vector3 desiredDir = GetDesiredMoveDirection();
            float playerSpeed = GetHorizontalSpeed();
            Vector3 ballFlatVel = new Vector3(_currentBall.Velocity.x, 0f, _currentBall.Velocity.z);
            float ballFlatSpeed = ballFlatVel.magnitude;

            // Caso 1: Jogador parou — pisa/amortece a bola imediatamente sem deixar escorregar
            if (desiredDir.sqrMagnitude < 0.01f)
            {
                if (ballFlatSpeed > idleTrapSpeedThreshold && _touchCooldownTimer <= 0.08f)
                {
                    _currentBall.TrapBall(0.18f);
                    _touchCooldownTimer = 0.15f;
                    OnDribbleFootTouch?.Invoke(0.2f);
                    return;
                }

                if (_touchCooldownTimer <= 0f && flatDist > idleTrapDistance)
                {
                    Vector3 restSpot = playerPos + transform.forward * 0.62f;
                    Vector3 pull = restSpot - ballPos;
                    pull.y = 0f;
                    if (pull.sqrMagnitude > 0.01f)
                    {
                        _currentBall.ApplyDribbleTouch(pull.normalized * Mathf.Min(pull.magnitude * 2.2f, 2.0f), 0f, 0.08f);
                        _touchCooldownTimer = 0.22f;
                    }
                }

                return;
            }

            // Caso 2: Em movimento — classifica entre corte de direção, trote curto ou sprint adiantado
            float velAlignment = ballFlatSpeed > 0.7f ? Vector3.Dot(ballFlatVel.normalized, desiredDir) : 1f;
            float posAlignment = flatDist > 0.25f ? Vector3.Dot(toBall / flatDist, desiredDir) : 1f;

            bool isCutting = velAlignment < 0.65f || posAlignment < 0.40f;
            bool isSprinting = _movement.IsSprinting && !isCutting && playerSpeed > 4.5f;

            if (_touchCooldownTimer > 0f)
            {
                // Permite antecipar o toque em cortes bruscos para a mudança de direção ficar afiada
                if (!(isCutting && _touchCooldownTimer <= 0.05f))
                {
                    return;
                }
            }

            float targetLead = isCutting ? cutTargetLead : (isSprinting ? sprintTargetLead : jogTargetLead);
            float horizon = isCutting ? cutTouchInterval : (isSprinting ? sprintTouchInterval : jogTouchInterval);
            float maxBonus = isCutting ? cutMaxAheadBonus : (isSprinting ? sprintMaxAheadBonus : jogMaxAheadBonus);

            // Se a bola já está na linha certa, na distância ideal e mais rápida que o atleta, deixa rolar livre até alcançar
            if (!isCutting)
            {
                float forwardDist = Vector3.Dot(toBall, desiredDir);
                float ballForwardSpeed = Vector3.Dot(ballFlatVel, desiredDir);
                if (forwardDist >= targetLead * 0.88f && ballForwardSpeed > playerSpeed + 0.25f)
                {
                    return;
                }
            }

            float effectiveRunSpeed = Mathf.Max(playerSpeed, isSprinting ? 7.6f : 3.8f);
            Vector3 futurePlayerPos = playerPos + desiredDir * (effectiveRunSpeed * horizon);
            Vector3 targetBallPos = futurePlayerPos + desiredDir * targetLead;

            Vector3 displacement = targetBallPos - ballPos;
            displacement.y = 0f;
            float distToTarget = displacement.magnitude;
            Vector3 touchDir = distToTarget > 0.001f ? displacement / distToTarget : desiredDir;

            // Calcula a velocidade exata para a bola chegar em targetBallPos compensando o atrito do gramado
            float estDecel = _currentBall.EstimateGroundDeceleration(effectiveRunSpeed);
            float requiredSpeed = (distToTarget / Mathf.Max(0.08f, horizon)) + 0.5f * estDecel * horizon;

            float minTouchSpeed = isCutting ? 3.0f : Mathf.Max(3.2f, playerSpeed + 0.50f);
            float maxTouchSpeed = effectiveRunSpeed + maxBonus;
            float finalTouchSpeed = Mathf.Clamp(requiredSpeed, minTouchSpeed, maxTouchSpeed);

            float momentumBlend = isCutting ? 0.05f : (isSprinting ? 0.16f : 0.12f);
            float intensity = isSprinting ? 1.0f : (isCutting ? 0.65f : 0.42f);

            _currentBall.ApplyDribbleTouch(touchDir * finalTouchSpeed, 0f, momentumBlend);
            _touchCooldownTimer = horizon;
            OnDribbleFootTouch?.Invoke(intensity);
        }

        private void UpdateGuidedDribbleOffset()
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
            float finalForce = passForce;

            if (TryGetAssistedPass(aimDir, out Vector3 assistedDir, out float assistedForce))
            {
                aimDir = assistedDir;
                finalForce = assistedForce;
            }

            aimDir.y = passLift;

            _currentBall.ReleaseAndKick(aimDir, finalForce);
            _currentBall = null;
            _pickupCooldownTimer = pickupCooldown;
            _touchCooldownTimer = 0f;
        }

        private bool TryGetAssistedPass(Vector3 aimDir, out Vector3 assistedDir, out float assistedForce)
        {
            assistedDir = aimDir;
            assistedForce = passForce;

            Vector3 flatAim = new Vector3(aimDir.x, 0f, aimDir.z);
            if (flatAim.sqrMagnitude < 0.001f) return false;
            flatAim.Normalize();

            int hitCount = Physics.OverlapSphereNonAlloc(transform.position, passAssistMaxRange, _teammateHits, playerLayer);

            Transform bestTarget = null;
            float bestScore = float.MaxValue;
            float bestDistance = 0f;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _teammateHits[i];
                if (col.transform == transform) continue;
                if (!col.TryGetComponent(out PlayerAgent candidate)) continue;
                if (candidate.Team != _agent.Team || candidate.IsStunned) continue;

                Vector3 toCandidate = col.transform.position - transform.position;
                toCandidate.y = 0f;
                float dist = toCandidate.magnitude;
                if (dist < 1.2f) continue;

                float angle = Vector3.Angle(flatAim, toCandidate / dist);
                if (angle > passAssistMaxAngle) continue;

                float gkPenalty = candidate.IsGoalkeeper ? 22f : 0f;
                float score = angle + dist * 0.45f + gkPenalty;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestTarget = col.transform;
                    bestDistance = dist;
                }
            }

            if (bestTarget == null) return false;

            Vector3 leadPos = bestTarget.position;
            if (bestTarget.TryGetComponent(out PlayerMovement mateMove) && mateMove.IsMoving)
            {
                leadPos += mateMove.MoveDirection * Mathf.Clamp(bestDistance * 0.12f, 0.3f, 1.5f);
            }

            Vector3 finalDir = leadPos - transform.position;
            finalDir.y = 0f;
            if (finalDir.sqrMagnitude < 0.001f) return false;

            assistedDir = finalDir.normalized;
            assistedForce = Mathf.Lerp(minAssistedPassForce, maxAssistedPassForce, Mathf.Clamp01(bestDistance / passAssistMaxRange));
            return true;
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
            _touchCooldownTimer = 0f;
        }

        private Vector3 GetDesiredMoveDirection()
        {
            Vector2 input = _agent.MoveInput;
            if (input.sqrMagnitude > 0.04f)
            {
                return new Vector3(input.x, 0f, input.y).normalized;
            }

            if (_movement.IsMoving)
            {
                Vector3 dir = _movement.MoveDirection;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    return dir.normalized;
                }
            }

            return Vector3.zero;
        }

        private float GetHorizontalSpeed()
        {
            if (_rb == null) return 0f;
            Vector3 vel = _rb.linearVelocity;
            return new Vector2(vel.x, vel.z).magnitude;
        }

        private Vector3 GetAimDirection()
        {
            Vector2 input = _agent.MoveInput;
            if (input.sqrMagnitude > 0.01f)
            {
                return new Vector3(input.x, 0f, input.y).normalized;
            }

            return transform.forward;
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
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, footReachRadius);
        }
    }
}