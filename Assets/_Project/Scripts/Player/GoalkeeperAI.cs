using System.Collections;
using UnityEngine;
using Showtime7.Ball;
using Showtime7.Core;

namespace Showtime7.Player
{
    [DefaultExecutionOrder(-40)]
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerBallControl))]
    public class GoalkeeperAI : MonoBehaviour
    {
        [Header("Referências (Auto-preenchido se vazio)")]
        [SerializeField] private BallController ball;

        [Header("Posicionamento na Baliza")]
        [SerializeField] private float homeLineX = -15.6f;
        [SerializeField] private float awayLineX = 15.6f;
        [SerializeField] private float maxPostOffsetZ = 2.05f;
        [SerializeField] private float trackingDeadzone = 0.12f;
        [SerializeField] private float lateralMoveScale = 0.85f;

        [Header("Defesa e Reflexo")]
        [SerializeField] private float saveReach = 1.65f;
        [SerializeField] private float maxSaveHeight = 2.35f;
        [SerializeField] private float catchMaxBallSpeed = 18.5f;
        [SerializeField] private float parryForce = 7.5f;
        [SerializeField] private float saveCooldown = 0.45f;

        [Header("Reposição de Bola")]
        [SerializeField] private float holdBeforePassSeconds = 0.75f;
        [SerializeField] private float distributionPassForce = 10.5f;
        [SerializeField] private float distributionLift = 0.05f;

        private PlayerAgent _agent;
        private PlayerBallControl _ballControl;
        private Coroutine _distributionRoutine;
        private float _saveCooldownTimer;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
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
        }

        private void Update()
        {
            if (!_agent.IsGoalkeeper || _agent.IsHumanControlled || ball == null) return;

            if (_saveCooldownTimer > 0f)
            {
                _saveCooldownTimer -= Time.deltaTime;
            }

            if (_ballControl.HasBall)
            {
                _agent.SetAICommands(Vector2.zero, false, false);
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

        private void TrackBallOnGoalLine()
        {
            float targetX = _agent.Team == TeamSide.Home ? homeLineX : awayLineX;
            float targetZ = Mathf.Clamp(ball.transform.position.z, -maxPostOffsetZ, maxPostOffsetZ);

            Vector3 targetPos = new Vector3(targetX, transform.position.y, targetZ);
            Vector3 delta = targetPos - transform.position;
            delta.y = 0f;

            if (delta.magnitude <= trackingDeadzone)
            {
                _agent.SetAICommands(Vector2.zero, false, false);
                return;
            }

            Vector2 moveDir = new Vector2(delta.x, delta.z).normalized * lateralMoveScale;
            bool needUrgentDive = Mathf.Abs(delta.z) > 1.1f && IsBallThreateningGoal();
            _agent.SetAICommands(moveDir, needUrgentDive, false);
        }

        private void TrySaveIncomingBall()
        {
            if (_saveCooldownTimer > 0f || _agent.IsStunned) return;

            // Só intervém em bola livre ou quando adversário chega cara a cara na pequena área
            if (ball.HasOwner && ball.CurrentOwnerTeam == _agent.Team) return;

            Vector3 ballPos = ball.transform.position;
            if (ballPos.y > maxSaveHeight) return;

            Vector2 flatDelta = new Vector2(ballPos.x - transform.position.x, ballPos.z - transform.position.z);
            if (flatDelta.magnitude > saveReach) return;

            // Se um adversário estiver colado com a bola, tira a posse dele
            if (ball.HasOwner && ball.CurrentOwner != null)
            {
                if (ball.CurrentOwner.TryGetComponent(out PlayerBallControl attackerControl))
                {
                    attackerControl.NotifyPossessionStolen(0.6f);
                }

                if (ball.CurrentOwner.TryGetComponent(out PlayerAgent attackerAgent))
                {
                    attackerAgent.ApplyStun(0.35f);
                }
            }

            float ballSpeed = ball.Velocity.magnitude;
            _saveCooldownTimer = saveCooldown;

            if (ballSpeed > catchMaxBallSpeed)
            {
                // Chutes muito fortes são espalmados para fora da zona central
                float clearX = _agent.Team == TeamSide.Home ? 1f : -1f;
                float clearZ = transform.position.z >= 0f ? 0.65f : -0.65f;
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
            PlayerAgent[] allAgents = FindObjectsByType<PlayerAgent>(FindObjectsSortMode.None);
            Transform bestTeammate = null;
            float bestScore = float.MaxValue;

            foreach (PlayerAgent candidate in allAgents)
            {
                if (candidate == _agent || candidate.Team != _agent.Team || candidate.IsGoalkeeper) continue;
                if (!candidate.gameObject.activeInHierarchy) continue;

                float dist = Vector3.Distance(transform.position, candidate.transform.position);
                if (dist < bestScore)
                {
                    bestScore = dist;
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
            return _agent.Team == TeamSide.Home ? vx < -3f : vx > 3f;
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