using System;
using System.Collections;
using UnityEngine;
using Showtime7.Ball;

namespace Showtime7.Player
{
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerMovement), typeof(PlayerBallControl))]
    public class PlayerTackle : MonoBehaviour
    {
        public event Action<Transform> OnTackleSuccess;

        [Header("Bote Defensivo")]
        [SerializeField] private LayerMask ballLayer;
        [SerializeField] private float tackleBurstSpeed = 12.0f;
        [SerializeField] private float tackleDuration = 0.18f;
        [SerializeField] private float tackleCooldown = 0.65f;
        [SerializeField] private float tackleReach = 1.4f;
        [SerializeField] private float tackleForwardOffset = 0.45f;
        [SerializeField] private float maxTackleBallHeight = 1.35f;

        [Header("Recompensa e Punição")]
        [SerializeField] private float victimStunDuration = 0.40f;
        [SerializeField] private float victimPickupCooldown = 0.55f;
        [SerializeField] private float missedTackleStun = 0.32f;

        private PlayerAgent _agent;
        private PlayerMovement _movement;
        private PlayerBallControl _ballControl;

        private Coroutine _tackleRoutine;
        private float _cooldownTimer;

        private readonly Collider[] _ballHits = new Collider[2];

        public bool IsTackling => _tackleRoutine != null;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _movement = GetComponent<PlayerMovement>();
            _ballControl = GetComponent<PlayerBallControl>();

            if (ballLayer.value == 0)
            {
                ballLayer = LayerMask.GetMask("Ball");
            }
        }

        private void OnDisable()
        {
            CancelTackle();
        }

        private void Update()
        {
            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= Time.deltaTime;
            }

            if (IsTackling || _cooldownTimer > 0f || _ballControl.HasBall || _agent.IsStunned) return;

            if (_agent.TacklePressed)
            {
                _tackleRoutine = StartCoroutine(TackleRoutine());
            }
        }

        public void CancelTackle()
        {
            if (_tackleRoutine != null)
            {
                StopCoroutine(_tackleRoutine);
                _tackleRoutine = null;
            }

            _movement.ClearVelocityOverride();
        }

        private IEnumerator TackleRoutine()
        {
            _cooldownTimer = tackleCooldown;

            Vector3 lungeDir = _movement.IsMoving ? _movement.MoveDirection : transform.forward;
            lungeDir.y = 0f;
            lungeDir = lungeDir.sqrMagnitude > 0.001f ? lungeDir.normalized : transform.forward;

            _movement.SetVelocityOverride(lungeDir * tackleBurstSpeed, tackleDuration);

            bool wonBall = false;
            bool evadedBySkill = false;
            float elapsed = 0f;

            while (elapsed < tackleDuration)
            {
                if (_agent.IsStunned)
                {
                    evadedBySkill = true;
                    break;
                }

                if (TryResolveTackleHit(lungeDir, out evadedBySkill))
                {
                    wonBall = true;
                    break;
                }

                if (evadedBySkill) break;

                elapsed += Time.deltaTime;
                yield return null;
            }

            _movement.ClearVelocityOverride();
            _tackleRoutine = null;

            // Errar o bote ou ser driblado na hora abre espaço real para o atacante passar
            if (!wonBall)
            {
                float penalty = evadedBySkill ? missedTackleStun * 1.25f : missedTackleStun;
                _agent.ApplyStun(penalty);
            }
        }

        private bool TryResolveTackleHit(Vector3 lungeDir, out bool evadedBySkill)
        {
            evadedBySkill = false;

            Vector3 probeCenter = transform.position + lungeDir * tackleForwardOffset;
            int hitCount = Physics.OverlapSphereNonAlloc(probeCenter, tackleReach, _ballHits, ballLayer);

            for (int i = 0; i < hitCount; i++)
            {
                if (!_ballHits[i].TryGetComponent(out BallController ball)) continue;

                // Bolas altas (como um Chapéu bem dado) passam acima do alcance do bote
                if (ball.transform.position.y > maxTackleBallHeight) continue;

                Transform previousOwner = ball.CurrentOwner;

                if (previousOwner != null)
                {
                    if (previousOwner == transform) continue;

                    if (previousOwner.TryGetComponent(out PlayerAgent ownerAgent))
                    {
                        // Nunca permite dar bote em companheiro nem no goleiro segurando a bola
                        if (ownerAgent.Team == _agent.Team || ownerAgent.IsGoalkeeper)
                        {
                            continue;
                        }
                    }

                    if (previousOwner.TryGetComponent(out PlayerSkillMoves ownerSkills) && ownerSkills.IsEvadingTackle)
                    {
                        evadedBySkill = true;
                        return false;
                    }

                    if (previousOwner.TryGetComponent(out PlayerSkillMoves activeSkills))
                    {
                        activeSkills.CancelActiveSkill();
                    }

                    if (previousOwner.TryGetComponent(out PlayerBallControl ownerBallControl))
                    {
                        ownerBallControl.NotifyPossessionStolen(victimPickupCooldown);
                    }

                    if (previousOwner.TryGetComponent(out PlayerAgent victimAgent))
                    {
                        victimAgent.ApplyStun(victimStunDuration);
                    }
                }

                if (_ballControl.ForceTakeBall(ball))
                {
                    OnTackleSuccess?.Invoke(previousOwner);
                    return true;
                }
            }

            return false;
        }
    }
}