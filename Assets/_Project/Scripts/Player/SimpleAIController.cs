using UnityEngine;
using Showtime7.Ball;
using Showtime7.Core;

namespace Showtime7.Player
{
    [DefaultExecutionOrder(-40)]
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerBallControl))]
    public class SimpleAIController : MonoBehaviour
    {
        [Header("Referências (Auto-preenchido se vazio)")]
        [SerializeField] private BallController ball;

        [Header("Balanceamento Humano")]
        [SerializeField] private float aiMoveScale = 0.86f;
        [SerializeField] private float kickoffReactionDelay = 0.45f;
        [SerializeField] private float aimInaccuracyZ = 1.45f;

        [Header("Ataque")]
        [SerializeField] private float shootRange = 10.5f;
        [SerializeField] private float shootChargeDuration = 0.32f;
        [SerializeField] private float shootCooldown = 1.6f;
        [SerializeField] private float sprintDistanceThreshold = 5.5f;

        [Header("Defesa")]
        [SerializeField] private float tackleTriggerDistance = 1.9f;
        [SerializeField] private float tackleDecisionCooldown = 1.15f;

        private PlayerAgent _agent;
        private PlayerBallControl _ballControl;

        private bool _isChargingShot;
        private float _shotChargeTimer;
        private float _shotCooldownTimer;
        private float _tackleDecisionTimer;
        private float _reactionTimer;
        private float _currentAimOffsetZ;
        private float _homeZLane;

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

            // Guarda o lado da quadra (faixa Z) onde o jogador inicia para dar amplitude sem amontoar
            _homeZLane = Mathf.Abs(transform.position.z) > 1.0f ? Mathf.Sign(transform.position.z) * 4.5f : 3.5f;
            _reactionTimer = kickoffReactionDelay;
        }

        private void Update()
        {
            if (_agent.IsHumanControlled || _agent.IsGoalkeeper || ball == null) return;

            if (_shotCooldownTimer > 0f) _shotCooldownTimer -= Time.deltaTime;
            if (_tackleDecisionTimer > 0f) _tackleDecisionTimer -= Time.deltaTime;

            if (_reactionTimer > 0f)
            {
                _reactionTimer -= Time.deltaTime;
                _agent.SetAICommands(Vector2.zero, false, false);
                return;
            }

            if (_agent.IsStunned)
            {
                _isChargingShot = false;
                _shotChargeTimer = 0f;
                return;
            }

            if (_ballControl.HasBall)
            {
                RunAttackBehavior();
                return;
            }

            _isChargingShot = false;
            _shotChargeTimer = 0f;

            // Se um companheiro está com a bola, abre espaço ofensivo para receber passe
            if (ball.HasOwner && ball.CurrentOwnerTeam == _agent.Team)
            {
                RunOffensiveSupportBehavior();
                return;
            }

            // Sem posse: apenas o atleta mais próximo da bola pressiona; os demais dão cobertura
            if (IsClosestOutfieldTeammateToBall())
            {
                RunDefensePressBehavior();
            }
            else
            {
                RunDefenseCoverBehavior();
            }
        }

        public void TriggerKickoffDelay()
        {
            _reactionTimer = kickoffReactionDelay;
            _isChargingShot = false;
            _shotChargeTimer = 0f;
        }

        private void RunAttackBehavior()
        {
            Vector3 targetGoal = GetOpponentGoalPosition();
            targetGoal.z = _currentAimOffsetZ;

            Vector3 toGoal = targetGoal - transform.position;
            toGoal.y = 0f;

            float distToGoal = toGoal.magnitude;
            Vector3 dirToGoal = distToGoal > 0.01f ? toGoal / distToGoal : transform.forward;
            Vector2 moveInput = new Vector2(dirToGoal.x, dirToGoal.z) * aiMoveScale;

            if (_isChargingShot)
            {
                _shotChargeTimer += Time.deltaTime;
                bool keepCharging = _shotChargeTimer < shootChargeDuration;

                _agent.SetAICommands(moveInput, false, keepCharging);

                if (!keepCharging)
                {
                    _isChargingShot = false;
                    _shotChargeTimer = 0f;
                    _shotCooldownTimer = shootCooldown;
                }
                return;
            }

            if (distToGoal <= shootRange && _shotCooldownTimer <= 0f)
            {
                _currentAimOffsetZ = Random.Range(-aimInaccuracyZ, aimInaccuracyZ);
                _isChargingShot = true;
                _shotChargeTimer = 0f;
                _agent.SetAICommands(moveInput, false, true);
                return;
            }

            bool shouldSprint = distToGoal > sprintDistanceThreshold;
            _agent.SetAICommands(moveInput, shouldSprint, false);
        }

        private void RunOffensiveSupportBehavior()
        {
            float attackDirX = _agent.Team == TeamSide.Home ? 1f : -1f;
            float supportX = Mathf.Clamp(ball.transform.position.x + attackDirX * 5.5f, -13.5f, 13.5f);
            float supportZ = ball.transform.position.z >= 0f ? -Mathf.Abs(_homeZLane) : Mathf.Abs(_homeZLane);

            MoveTowardsPoint(new Vector3(supportX, 0f, supportZ), 1.4f, false);
        }

        private void RunDefensePressBehavior()
        {
            Vector3 toBall = ball.transform.position - transform.position;
            toBall.y = 0f;

            float distToBall = toBall.magnitude;
            Vector3 dirToBall = distToBall > 0.01f ? toBall / distToBall : Vector3.zero;
            Vector2 moveInput = new Vector2(dirToBall.x, dirToBall.z) * aiMoveScale;

            bool shouldSprint = distToBall > 4.0f;
            _agent.SetAICommands(moveInput, shouldSprint, false);

            bool opponentHasBall = ball.HasOwner && ball.CurrentOwnerTeam != _agent.Team;
            if (opponentHasBall && distToBall <= tackleTriggerDistance && _tackleDecisionTimer <= 0f)
            {
                _agent.TriggerAITackle();
                _tackleDecisionTimer = tackleDecisionCooldown;
            }
        }

        private void RunDefenseCoverBehavior()
        {
            Vector3 ownGoal = GetOwnGoalPosition();
            Vector3 coverPos = Vector3.Lerp(ball.transform.position, ownGoal, 0.45f);
            coverPos.x = Mathf.Clamp(coverPos.x, -13.5f, 13.5f);
            coverPos.z = Mathf.Clamp(coverPos.z + Mathf.Sign(_homeZLane) * 2.2f, -7.5f, 7.5f);

            MoveTowardsPoint(coverPos, 1.2f, false);
        }

        private void MoveTowardsPoint(Vector3 targetPoint, float stopRadius, bool allowSprint)
        {
            Vector3 delta = targetPoint - transform.position;
            delta.y = 0f;

            if (delta.magnitude <= stopRadius)
            {
                _agent.SetAICommands(Vector2.zero, false, false);
                return;
            }

            Vector2 moveInput = new Vector2(delta.x, delta.z).normalized * aiMoveScale;
            _agent.SetAICommands(moveInput, allowSprint && delta.magnitude > 5f, false);
        }

        private bool IsClosestOutfieldTeammateToBall()
        {
            float myDistSqr = (ball.transform.position - transform.position).sqrMagnitude;
            PlayerAgent[] allAgents = FindObjectsByType<PlayerAgent>(FindObjectsSortMode.None);

            foreach (PlayerAgent other in allAgents)
            {
                if (other == _agent || other.Team != _agent.Team || other.IsGoalkeeper) continue;
                if (!other.gameObject.activeInHierarchy || other.IsStunned) continue;

                float otherDistSqr = (ball.transform.position - other.transform.position).sqrMagnitude;
                if (otherDistSqr + 0.25f < myDistSqr)
                {
                    return false;
                }
            }

            return true;
        }

        private Vector3 GetOpponentGoalPosition()
        {
            return _agent.Team == TeamSide.Home
                ? new Vector3(17.5f, 0f, 0f)
                : new Vector3(-17.5f, 0f, 0f);
        }

        private Vector3 GetOwnGoalPosition()
        {
            return _agent.Team == TeamSide.Home
                ? new Vector3(-16.5f, 0f, 0f)
                : new Vector3(16.5f, 0f, 0f);
        }
    }
}