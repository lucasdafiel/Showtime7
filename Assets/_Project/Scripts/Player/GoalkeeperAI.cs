using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Showtime7.Ball;
using Showtime7.Core;

namespace Showtime7.Player
{
    [DefaultExecutionOrder(-40)]
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerMovement), typeof(PlayerBallControl))]
    public class GoalkeeperAI : MonoBehaviour
    {
        [Header("Referências (Auto-preenchido se vazio)")]
        [SerializeField] private BallController ball;

        [Header("Posicionamento na Baliza")]
        [SerializeField] private float homeLineX = -22.4f;
        [SerializeField] private float awayLineX = 22.4f;
        [SerializeField] private float maxPostOffsetZ = 2.15f;
        [SerializeField] private float trackingDeadzone = 0.08f;
        [SerializeField] private float lateralMoveScale = 1.0f;
        [SerializeField] private float shotPredictionMaxTime = 0.65f;

        [Header("Defesa e Reflexo")]
        [SerializeField] private float saveReach = 1.75f;
        [SerializeField] private float maxSaveHeight = 2.4f;
        [SerializeField] private float catchMaxBallSpeed = 19.5f;
        [SerializeField] private float parryForce = 8.2f;
        [SerializeField] private float saveCooldown = 0.45f;

        [Header("Reposição de Bola")]
        [SerializeField] private float holdBeforePassSeconds = 0.55f;
        [SerializeField] private float distributionPassForce = 14.0f;
        [SerializeField] private float distributionLift = 0.05f;

        private PlayerAgent _agent;
        private PlayerMovement _movement;
        private PlayerBallControl _ballControl;
        private Coroutine _distributionRoutine;
        private float _saveCooldownTimer;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _movement = GetComponent<PlayerMovement>();
            _ballControl = GetComponent<PlayerBallControl>();
        }

        private void Start()
        {
            if (ball == null)
            {
                ball = FindAnyObjectByType<BallController>();
            }
        }

        private void OnDisable()
        {
            CancelDistribution();
            _movement?.ClearFacingOverride();
        }

        private void Update()
        {
            if (!_agent.IsGoalkeeper || _agent.IsHumanControlled || ball == null) return;

            if (_saveCooldownTimer > 0f)
            {
                _saveCooldownTimer -= Time.deltaTime;
            }

            UpdateGoalkeeperFacing();

            if (_ballControl.HasBall)
            {
                StepOutOfGoalLineIfNeeded();
                if (_distributionRoutine == null)
                {
                    _distributionRoutine = StartCoroutine(DistributeBallRoutine());
                }
                return;
            }

            CancelDistribution();
            TrackBallOnGoalLine();
            TrySaveIncomingBall();
        }

        private void UpdateGoalkeeperFacing()
        {
            // Garante que o goleiro sempre encare o campo (DribblePoint nunca aponta para dentro do próprio gol)
            float forwardSign = _agent.Team == TeamSide.Home ? 1f : -1f;
            Vector3 toBall = ball.transform.position - transform.position;
            toBall.y = 0f;

            Vector3 faceDir = new Vector3(
                Mathf.Max(Mathf.Abs(toBall.x), 3.0f) * forwardSign,
                0f,
                Mathf.Clamp(toBall.z, -3.5f, 3.5f)
            );

            _movement.SetFacingOverride(faceDir);
        }

        private void StepOutOfGoalLineIfNeeded()
        {
            float targetX = _agent.Team == TeamSide.Home ? homeLineX : awayLineX;
            bool behindLine = _agent.Team == TeamSide.Home
                ? transform.position.x < targetX - 0.1f
                : transform.position.x > targetX + 0.1f;

            if (behindLine)
            {
                float stepX = _agent.Team == TeamSide.Home ? 1f : -1f;
                _agent.SetAICommands(new Vector2(stepX, 0f), false, false);
            }
            else
            {
                _agent.SetAICommands(Vector2.zero, false, false);
            }
        }

        private void TrackBallOnGoalLine()
        {
            float targetX = _agent.Team == TeamSide.Home ? homeLineX : awayLineX;
            float desiredZ = ball.transform.position.z;

            // Antecipa o ponto onde um chute cruzado vai chegar na linha do gol
            bool threatening = IsBallThreateningGoal();
            if (threatening && Mathf.Abs(ball.Velocity.x) > 1.0f)
            {
                float timeToLine = Mathf.Clamp((targetX - ball.transform.position.x) / ball.Velocity.x, 0f, shotPredictionMaxTime);
                desiredZ = ball.transform.position.z + ball.Velocity.z * timeToLine;
            }

            float targetZ = Mathf.Clamp(desiredZ, -maxPostOffsetZ, maxPostOffsetZ);

            Vector3 targetPos = new Vector3(targetX, transform.position.y, targetZ);
            Vector3 delta = targetPos - transform.position;
            delta.y = 0f;

            if (delta.magnitude <= trackingDeadzone)
            {
                _agent.SetAICommands(Vector2.zero, false, false);
                return;
            }

            Vector2 moveDir = new Vector2(delta.x, delta.z).normalized * lateralMoveScale;
            bool needUrgentDive = threatening && Mathf.Abs(targetZ - transform.position.z) > 0.35f;
            _agent.SetAICommands(moveDir, needUrgentDive, false);
        }

        private void TrySaveIncomingBall()
        {
            if (_saveCooldownTimer > 0f || _agent.IsStunned) return;
            if (ball.HasOwner && ball.CurrentOwnerTeam == _agent.Team) return;

            Vector3 ballPos = ball.transform.position;
            if (ballPos.y > maxSaveHeight) return;

            Vector2 flatDelta = new Vector2(ballPos.x - transform.position.x, ballPos.z - transform.position.z);
            if (flatDelta.magnitude > saveReach) return;

            if (ball.HasOwner && ball.CurrentOwner != null)
            {
                if (ball.CurrentOwner.TryGetComponent(out PlayerBallControl attackerControl))
                {
                    attackerControl.NotifyPossessionStolen(0.65f);
                }

                if (ball.CurrentOwner.TryGetComponent(out PlayerAgent attackerAgent))
                {
                    attackerAgent.ApplyStun(0.4f);
                }
            }

            float ballSpeed = ball.Velocity.magnitude;
            _saveCooldownTimer = saveCooldown;

            if (ballSpeed > catchMaxBallSpeed)
            {
                float clearX = _agent.Team == TeamSide.Home ? 1f : -1f;
                float clearZ = transform.position.z >= 0f ? 0.7f : -0.7f;
                Vector3 parryDir = new Vector3(clearX, 0.25f, clearZ).normalized;
                ball.ReleaseAndKick(parryDir, parryForce);
            }
            else
            {
                _ballControl.ForceTakeBall(ball);
            }
        }

        private IEnumerator DistributeBallRoutine()
        {
            yield return new WaitForSeconds(holdBeforePassSeconds);

            if (_ballControl.HasBall)
            {
                Vector3 passDir = GetBestTeammateDirection();
                passDir.y = distributionLift;
                _saveCooldownTimer = saveCooldown;
                _ballControl.LaunchBallFromSkill(passDir.normalized, distributionPassForce, 0.55f);
            }

            _distributionRoutine = null;
        }

        private Vector3 GetBestTeammateDirection()
        {
            IReadOnlyList<PlayerAgent> teammates = TeamRosterManager.Instance != null
                ? TeamRosterManager.Instance.GetOutfieldPlayers(_agent.Team)
                : FindObjectsByType<PlayerAgent>();

            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = TeamRosterManager.Instance != null
                ? TeamRosterManager.Instance.GetOutfieldPlayers(rivalTeam)
                : null;

            Transform bestTeammate = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent candidate = teammates[i];
                if (candidate == null || candidate == _agent || candidate.Team != _agent.Team || candidate.IsGoalkeeper) continue;
                if (!candidate.gameObject.activeInHierarchy) continue;

                float dist = Vector3.Distance(transform.position, candidate.transform.position);
                float pressurePenalty = 0f;

                if (opponents != null)
                {
                    for (int j = 0; j < opponents.Count; j++)
                    {
                        PlayerAgent opp = opponents[j];
                        if (opp == null || !opp.gameObject.activeInHierarchy) continue;

                        float oppDist = Vector3.Distance(candidate.transform.position, opp.transform.position);
                        if (oppDist < 3.5f)
                        {
                            pressurePenalty += (3.5f - oppDist) * 3.0f;
                        }
                    }
                }

                // Prefere companheiros próximos nas laterais e desmarcados
                float score = dist + pressurePenalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestTeammate = candidate.transform;
                }
            }

            if (bestTeammate != null)
            {
                Vector3 dir = bestTeammate.position - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f) return dir.normalized;
            }

            return _agent.Team == TeamSide.Home ? Vector3.right : Vector3.left;
        }

        private bool IsBallThreateningGoal()
        {
            float vx = ball.Velocity.x;
            return _agent.Team == TeamSide.Home ? vx < -2.5f : vx > 2.5f;
        }

        private void CancelDistribution()
        {
            if (_distributionRoutine != null)
            {
                StopCoroutine(_distributionRoutine);
                _distributionRoutine = null;
            }
        }
    }
}