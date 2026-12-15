using UnityEngine;
using Showtime7.Ball;
using Showtime7.Core;

namespace Showtime7.Player
{
    // Roda logo após PlayerAgent (-50) e antes dos executores (0)
    [DefaultExecutionOrder(-40)]
    [RequireComponent(typeof(PlayerAgent), typeof(PlayerBallControl))]
    public class SimpleAIController : MonoBehaviour
    {
        [Header("Referências (Auto-preenchido se vazio)")]
        [SerializeField] private BallController ball;

        [Header("Ataque")]
        [SerializeField] private float shootRange = 12.5f;
        [SerializeField] private float shootChargeDuration = 0.35f;
        [SerializeField] private float shootCooldown = 1.4f;
        [SerializeField] private float sprintDistanceThreshold = 4.5f;

        [Header("Defesa")]
        [SerializeField] private float tackleTriggerDistance = 2.0f;
        [SerializeField] private float tackleDecisionCooldown = 0.95f;

        private PlayerAgent _agent;
        private PlayerBallControl _ballControl;

        private bool _isChargingShot;
        private float _shotChargeTimer;
        private float _shotCooldownTimer;
        private float _tackleDecisionTimer;

        private void Awake()
        {
            _agent = GetComponent<PlayerAgent>();
            _ballControl = GetComponent<PlayerBallControl>();
        }

        private void Start()
        {
            if (ball == null)
            {
                ball = FindFirstObjectByType<BallController>();
            }
        }

        private void Update()
        {
            if (_agent.IsHumanControlled || ball == null) return;

            if (_shotCooldownTimer > 0f) _shotCooldownTimer -= Time.deltaTime;
            if (_tackleDecisionTimer > 0f) _tackleDecisionTimer -= Time.deltaTime;

            if (_agent.IsStunned)
            {
                _isChargingShot = false;
                _shotChargeTimer = 0f;
                return;
            }

            if (_ballControl.HasBall)
            {
                RunAttackBehavior();
            }
            else
            {
                _isChargingShot = false;
                _shotChargeTimer = 0f;
                RunDefenseBehavior();
            }
        }

        private void RunAttackBehavior()
        {
            Vector3 targetGoal = GetOpponentGoalPosition();
            Vector3 toGoal = targetGoal - transform.position;
            toGoal.y = 0f;

            float distToGoal = toGoal.magnitude;
            Vector3 dirToGoal = distToGoal > 0.01f ? toGoal / distToGoal : transform.forward;
            Vector2 moveInput = new Vector2(dirToGoal.x, dirToGoal.z);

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
                _isChargingShot = true;
                _shotChargeTimer = 0f;
                _agent.SetAICommands(moveInput, false, true);
                return;
            }

            bool shouldSprint = distToGoal > sprintDistanceThreshold;
            _agent.SetAICommands(moveInput, shouldSprint, false);
        }

        private void RunDefenseBehavior()
        {
            Vector3 toBall = ball.transform.position - transform.position;
            toBall.y = 0f;

            float distToBall = toBall.magnitude;
            Vector3 dirToBall = distToBall > 0.01f ? toBall / distToBall : Vector3.zero;
            Vector2 moveInput = new Vector2(dirToBall.x, dirToBall.z);

            bool shouldSprint = distToBall > 3.0f;
            _agent.SetAICommands(moveInput, shouldSprint, false);

            // Só dispara bote quando o adversário está com a posse e dentro do alcance
            bool opponentHasBall = ball.HasOwner && ball.CurrentOwnerTeam != _agent.Team;
            if (opponentHasBall && distToBall <= tackleTriggerDistance && _tackleDecisionTimer <= 0f)
            {
                _agent.TriggerAITackle();
                _tackleDecisionTimer = tackleDecisionCooldown;
            }
        }

        private Vector3 GetOpponentGoalPosition()
        {
            // Home ataca a baliza Leste (+18), Away ataca a baliza Oeste (-18)
            return _agent.Team == TeamSide.Home
                ? new Vector3(17.5f, 0f, 0f)
                : new Vector3(-17.5f, 0f, 0f);
        }
    }
}