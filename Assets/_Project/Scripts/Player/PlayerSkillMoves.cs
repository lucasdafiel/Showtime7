using System;
using System.Collections;
using UnityEngine;
using Showtime7.Ball;

namespace Showtime7.Player
{
    public enum SkillMoveType
    {
        None,
        SharpCutLeft,
        SharpCutRight,
        Elastico,
        Panna,
        Flick
    }

    [RequireComponent(typeof(PlayerAgent), typeof(PlayerMovement), typeof(PlayerBallControl))]
    public class PlayerSkillMoves : MonoBehaviour
    {
        // Evento pronto para alimentar Trunfo Gol de Placa (3s), Modo Flow e Gaiola X1
        public event Action<SkillMoveType, Vector3> OnSkillMoveExecuted;

        [Header("Geral")]
        [SerializeField] private float globalCooldown = 0.45f;
        [SerializeField] private float stickTriggerThreshold = 0.6f;
        [SerializeField] private float stickResetThreshold = 0.25f;

        [Header("Interação contra Marcador")]
        [SerializeField] private LayerMask playerLayer;
        [SerializeField] private float dribbleBreakRadius = 2.8f;
        [SerializeField] private float pannaPassThroughDuration = 0.30f;

        [Header("1. Corte Seco (Sharp Cut)")]
        [SerializeField] private float cutBurstSpeed = 11.5f;
        [SerializeField] private float cutDuration = 0.22f;
        [SerializeField] private float cutBallSideOffset = 0.65f;

        [Header("2. Elástico")]
        [SerializeField] private float elasticoFeintDuration = 0.14f;
        [SerializeField] private float elasticoSnapDuration = 0.22f;
        [SerializeField] private float elasticoFeintOffset = 0.95f;
        [SerializeField] private float elasticoSnapOffset = 0.75f;
        [SerializeField] private float elasticoFeintSpeed = 4.5f;
        [SerializeField] private float elasticoExitSpeed = 11.5f;

        [Header("3. Caneta (Panna)")]
        [SerializeField] private float pannaBallForce = 5.8f;
        [SerializeField] private float pannaBallLift = 0.02f;
        [SerializeField] private float pannaPickupCooldown = 0.28f;
        [SerializeField] private float pannaChaseSpeed = 10.8f;
        [SerializeField] private float pannaBurstDuration = 0.26f;

        [Header("4. Chapéu (Flick)")]
        [SerializeField] private float flickBallForce = 4.7f;
        [SerializeField] private float flickForwardRatio = 0.48f;
        [SerializeField] private float flickUpRatio = 0.88f;
        [SerializeField] private float flickPickupCooldown = 0.38f;
        [SerializeField] private float flickFollowSpeed = 8.5f;
        [SerializeField] private float flickBurstDuration = 0.24f;

        private PlayerAgent _agent;
        private PlayerMovement _movement;
        private PlayerBallControl _ballControl;

        private Coroutine _activeSkillRoutine;
        private float _cooldownTimer;
        private bool _skillStickArmed = true;

        private readonly Collider[] _defenderHits = new Collider[4];

        public bool IsPerformingSkill => _activeSkillRoutine != null;
        public bool IsEvadingTackle { get; private set; }

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _movement = GetComponent<PlayerMovement>();
            _ballControl = GetComponent<PlayerBallControl>();

            if (playerLayer.value == 0)
            {
                playerLayer = LayerMask.GetMask("Player");
            }
        }

        private void OnDisable()
        {
            CancelActiveSkill();
        }

        private void Update()
        {
            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= Time.deltaTime;
            }

            Vector2 stickInput = _agent.SkillStickInput;
            if (stickInput.magnitude < stickResetThreshold)
            {
                _skillStickArmed = true;
            }

            if (IsPerformingSkill || _cooldownTimer > 0f || !_ballControl.HasBall || _agent.IsStunned) return;

            if (_agent.SkillSpecialPressed)
            {
                StartSkill(SkillMoveType.Elastico);
                return;
            }

            if (_skillStickArmed && stickInput.magnitude >= stickTriggerThreshold)
            {
                _skillStickArmed = false;
                SkillMoveType chosenMove = ResolveRelativeSkill(stickInput);
                if (chosenMove != SkillMoveType.None)
                {
                    StartSkill(chosenMove);
                }
            }
        }

        public void CancelActiveSkill()
        {
            if (_activeSkillRoutine != null)
            {
                StopCoroutine(_activeSkillRoutine);
                _activeSkillRoutine = null;
            }

            IsEvadingTackle = false;
            _movement.ClearVelocityOverride();
            _ballControl.ClearSkillDribbleOffset();
        }

        private SkillMoveType ResolveRelativeSkill(Vector2 stickInput)
        {
            Vector3 worldStickDir = new Vector3(stickInput.x, 0f, stickInput.y).normalized;
            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            float forwardDot = Vector3.Dot(worldStickDir, forward);
            float rightDot = Vector3.Dot(worldStickDir, right);

            if (Mathf.Abs(forwardDot) >= Mathf.Abs(rightDot))
            {
                return forwardDot >= 0f ? SkillMoveType.Panna : SkillMoveType.Flick;
            }

            return rightDot >= 0f ? SkillMoveType.SharpCutRight : SkillMoveType.SharpCutLeft;
        }

        private void StartSkill(SkillMoveType moveType)
        {
            _cooldownTimer = globalCooldown;
            ApplyDribbleEffectOnNearbyDefenders(moveType);
            OnSkillMoveExecuted?.Invoke(moveType, transform.position);

            switch (moveType)
            {
                case SkillMoveType.SharpCutLeft:
                    _activeSkillRoutine = StartCoroutine(SharpCutRoutine(-1f));
                    break;
                case SkillMoveType.SharpCutRight:
                    _activeSkillRoutine = StartCoroutine(SharpCutRoutine(1f));
                    break;
                case SkillMoveType.Elastico:
                    _activeSkillRoutine = StartCoroutine(ElasticoRoutine());
                    break;
                case SkillMoveType.Panna:
                    _activeSkillRoutine = StartCoroutine(PannaRoutine());
                    break;
                case SkillMoveType.Flick:
                    _activeSkillRoutine = StartCoroutine(FlickRoutine());
                    break;
            }
        }

        private void ApplyDribbleEffectOnNearbyDefenders(SkillMoveType moveType)
        {
            Vector3 forward = GetFlatForward();
            BallController ball = _ballControl.CurrentBall;

            float stunDuration = moveType switch
            {
                SkillMoveType.SharpCutLeft or SkillMoveType.SharpCutRight => 0.40f,
                SkillMoveType.Elastico => 0.55f,
                SkillMoveType.Panna => 0.65f,
                SkillMoveType.Flick => 0.45f,
                _ => 0f
            };

            int hitCount = Physics.OverlapSphereNonAlloc(transform.position, dribbleBreakRadius, _defenderHits, playerLayer);

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _defenderHits[i];
                if (col.transform == transform) continue;
                if (!col.TryGetComponent(out PlayerAgent otherAgent)) continue;
                if (otherAgent.Team == _agent.Team) continue;
                if (otherAgent.IsGoalkeeper) continue;

                Vector3 toDefender = col.transform.position - transform.position;
                toDefender.y = 0f;
                if (toDefender.sqrMagnitude < 0.001f) continue;

                // Só desequilibra marcadores que estão à frente do driblador
                if (Vector3.Dot(forward, toDefender.normalized) < 0.15f) continue;

                otherAgent.ApplyStun(stunDuration);

                // Na Caneta, deixa a bola passar limpa pela cápsula do marcador na Caixa Cinza
                if (moveType == SkillMoveType.Panna && ball != null)
                {
                    ball.TemporarilyIgnoreCollider(col, pannaPassThroughDuration);
                }
            }
        }

        private IEnumerator SharpCutRoutine(float sideSign)
        {
            IsEvadingTackle = true;

            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 cutDir = (right * sideSign + forward * 0.25f).normalized;

            _ballControl.SetSkillDribbleOffset(new Vector3(cutBallSideOffset * sideSign, 0f, 0.2f));
            _movement.SetVelocityOverride(cutDir * cutBurstSpeed, cutDuration);

            float elapsed = 0f;
            while (elapsed < cutDuration)
            {
                if (!_ballControl.HasBall) break;

                elapsed += Time.deltaTime;
                yield return null;
            }

            FinishSkill();
        }

        private IEnumerator ElasticoRoutine()
        {
            IsEvadingTackle = true;

            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            float exitSign = 1f;
            if (_movement.IsMoving)
            {
                float moveSide = Vector3.Dot(_movement.MoveDirection, right);
                if (Mathf.Abs(moveSide) > 0.2f)
                {
                    exitSign = Mathf.Sign(moveSide);
                }
            }

            float feintSign = -exitSign;

            Vector3 feintDir = (forward * 0.7f + right * feintSign * 0.7f).normalized;
            _ballControl.SetSkillDribbleOffset(new Vector3(elasticoFeintOffset * feintSign, 0f, 0.25f));
            _movement.SetVelocityOverride(feintDir * elasticoFeintSpeed, elasticoFeintDuration);

            float elapsed = 0f;
            while (elapsed < elasticoFeintDuration)
            {
                if (!_ballControl.HasBall)
                {
                    FinishSkill();
                    yield break;
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            Vector3 exitDir = (forward * 0.85f + right * exitSign * 0.55f).normalized;
            _ballControl.SetSkillDribbleOffset(new Vector3(elasticoSnapOffset * exitSign, 0f, 0.35f));
            _movement.SetVelocityOverride(exitDir * elasticoExitSpeed, elasticoSnapDuration);

            elapsed = 0f;
            while (elapsed < elasticoSnapDuration)
            {
                if (!_ballControl.HasBall) break;

                elapsed += Time.deltaTime;
                yield return null;
            }

            FinishSkill();
        }

        private IEnumerator PannaRoutine()
        {
            IsEvadingTackle = true;

            Vector3 forward = GetFlatForward();
            Vector3 launchDir = (forward + Vector3.up * pannaBallLift).normalized;

            _ballControl.LaunchBallFromSkill(launchDir, pannaBallForce, pannaPickupCooldown);
            _movement.SetVelocityOverride(forward * pannaChaseSpeed, pannaBurstDuration);

            yield return new WaitForSeconds(pannaBurstDuration);
            FinishSkill();
        }

        private IEnumerator FlickRoutine()
        {
            IsEvadingTackle = true;

            Vector3 forward = GetFlatForward();
            Vector3 launchDir = (forward * flickForwardRatio + Vector3.up * flickUpRatio).normalized;

            _ballControl.LaunchBallFromSkill(launchDir, flickBallForce, flickPickupCooldown);
            _movement.SetVelocityOverride(forward * flickFollowSpeed, flickBurstDuration);

            yield return new WaitForSeconds(flickBurstDuration);
            FinishSkill();
        }

        private void FinishSkill()
        {
            IsEvadingTackle = false;
            _movement.ClearVelocityOverride();
            _ballControl.ClearSkillDribbleOffset();
            _activeSkillRoutine = null;
        }

        private Vector3 GetFlatForward()
        {
            Vector3 dir = _movement.IsMoving ? _movement.MoveDirection : transform.forward;
            dir.y = 0f;
            return dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.right;
        }
    }
}