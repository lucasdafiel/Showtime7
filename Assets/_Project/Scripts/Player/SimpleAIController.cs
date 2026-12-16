using System.Collections.Generic;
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
        [SerializeField] private float aimInaccuracyZ = 1.6f;

        [Header("Ataque e Passe")]
        [SerializeField] private float shootRange = 11.0f;
        [SerializeField] private float shootChargeDuration = 0.34f;
        [SerializeField] private float shootCooldown = 1.6f;
        [SerializeField] private float aiPassCooldown = 1.15f;
        [SerializeField] private float pressurePassDistance = 2.7f;
        [SerializeField] private float sprintDistanceThreshold = 5.5f;

        [Header("Defesa e Espaçamento 7v7")]
        [SerializeField] private float tackleTriggerDistance = 1.9f;
        [SerializeField] private float tackleDecisionCooldown = 1.15f;
        [SerializeField] private float teammateSeparationRadius = 2.6f;
        [SerializeField] private float teammateSeparationWeight = 0.7f;

        private PlayerAgent _agent;
        private PlayerBallControl _ballControl;

        private TacticalRole _role = TacticalRole.Meia;
        private Vector3 _formationAnchor;
        private bool _hasConfiguredSlot;

        private bool _isChargingShot;
        private float _shotChargeTimer;
        private float _shotCooldownTimer;
        private float _passCooldownTimer;
        private float _tackleDecisionTimer;
        private float _reactionTimer;
        private float _currentAimOffsetZ;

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

            if (!_hasConfiguredSlot)
            {
                _formationAnchor = transform.position;
            }

            _reactionTimer = kickoffReactionDelay;
        }

        public void ConfigureTacticalSlot(Vector3 anchorPosition, TacticalRole role)
        {
            _formationAnchor = anchorPosition;
            _role = role;
            _hasConfiguredSlot = true;
        }

        public void TriggerKickoffDelay()
        {
            _reactionTimer = kickoffReactionDelay;
            _isChargingShot = false;
            _shotChargeTimer = 0f;
        }

        private void Update()
        {
            if (_agent.IsHumanControlled || _agent.IsGoalkeeper || ball == null) return;

            if (_shotCooldownTimer > 0f) _shotCooldownTimer -= Time.deltaTime;
            if (_passCooldownTimer > 0f) _passCooldownTimer -= Time.deltaTime;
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

            if (ball.HasOwner && ball.CurrentOwnerTeam == _agent.Team)
            {
                RunOffensiveSupportBehavior();
                return;
            }

            if (IsClosestOutfieldTeammateToBall())
            {
                RunDefensePressBehavior();
            }
            else
            {
                RunDefenseCoverBehavior();
            }
        }

        private void RunAttackBehavior()
        {
            Vector3 targetGoal = GetOpponentGoalPosition();
            targetGoal.z = _currentAimOffsetZ;

            Vector3 toGoal = targetGoal - transform.position;
            toGoal.y = 0f;

            float distToGoal = toGoal.magnitude;
            Vector3 dirToGoal = distToGoal > 0.01f ? toGoal / distToGoal : transform.forward;

            // Se está carregando o chute, conclui a finalização
            if (_isChargingShot)
            {
                _shotChargeTimer += Time.deltaTime;
                bool keepCharging = _shotChargeTimer < shootChargeDuration;

                Vector2 shotAim = new Vector2(dirToGoal.x, dirToGoal.z) * aiMoveScale;
                _agent.SetAICommands(shotAim, false, keepCharging);

                if (!keepCharging)
                {
                    _isChargingShot = false;
                    _shotChargeTimer = 0f;
                    _shotCooldownTimer = shootCooldown;
                }
                return;
            }

            bool underPressure = IsOpponentPressingAhead(dirToGoal, pressurePassDistance);

            // Toca a bola se estiver pressionado ou se houver um companheiro bem avançado e livre
            if (_passCooldownTimer <= 0f && (underPressure || distToGoal > shootRange + 2.5f))
            {
                if (TryFindBestPassDirection(underPressure, out Vector3 passDir))
                {
                    _agent.SetAICommands(new Vector2(passDir.x, passDir.z), false, false);
                    _agent.TriggerAIPass();
                    _passCooldownTimer = aiPassCooldown;
                    return;
                }
            }

            if (distToGoal <= shootRange && _shotCooldownTimer <= 0f && !underPressure)
            {
                _currentAimOffsetZ = Random.Range(-aimInaccuracyZ, aimInaccuracyZ);
                _isChargingShot = true;
                _shotChargeTimer = 0f;

                Vector2 startAim = new Vector2(dirToGoal.x, dirToGoal.z) * aiMoveScale;
                _agent.SetAICommands(startAim, false, true);
                return;
            }

            Vector2 moveInput = new Vector2(dirToGoal.x, dirToGoal.z) * aiMoveScale;
            bool shouldSprint = distToGoal > sprintDistanceThreshold && !underPressure;
            _agent.SetAICommands(moveInput, shouldSprint, false);
        }

        private void RunOffensiveSupportBehavior()
        {
            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;
            float ballX = ball.transform.position.x;

            // Deslocamento ofensivo diferente por função mantém amplitude e profundidade sem bolinho
            float pushOffset = _role switch
            {
                TacticalRole.Pivo => 7.5f,
                TacticalRole.AlaLeft or TacticalRole.AlaRight => 6.0f,
                TacticalRole.Meia => 4.2f,
                TacticalRole.FixoLeft or TacticalRole.FixoRight => 2.5f,
                _ => 4.5f
            };

            float targetX = Mathf.Lerp(_formationAnchor.x + attackDir * pushOffset, ballX + attackDir * 4.5f, 0.45f);
            float targetZ = _formationAnchor.z;

            if (_role == TacticalRole.AlaLeft || _role == TacticalRole.AlaRight)
            {
                targetZ = Mathf.Sign(_formationAnchor.z) * 6.5f;
            }
            else if (_role == TacticalRole.Pivo)
            {
                // Pivô se oferece no lado oposto da bola para abrir linha de passe na área
                targetZ = ball.transform.position.z >= 0f ? -2.2f : 2.2f;
            }

            Vector3 supportPos = new Vector3(
                Mathf.Clamp(targetX, -13.5f, 13.5f),
                0f,
                Mathf.Clamp(targetZ, -7.8f, 7.8f)
            );

            MoveTowardsPointWithSeparation(supportPos, 1.3f, false);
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
            bool ownerIsGoalkeeper = ball.HasOwner && ball.CurrentOwner != null &&
                                     ball.CurrentOwner.TryGetComponent(out PlayerAgent ownerAgent) &&
                                     ownerAgent.IsGoalkeeper;

            if (opponentHasBall && !ownerIsGoalkeeper && distToBall <= tackleTriggerDistance && _tackleDecisionTimer <= 0f)
            {
                _agent.TriggerAITackle();
                _tackleDecisionTimer = tackleDecisionCooldown;
            }
        }

        private void RunDefenseCoverBehavior()
        {
            Vector3 ownGoal = GetOwnGoalPosition();
            Vector3 ballPos = ball.transform.position;

            // Zonas compactas entre a âncora tática e o próprio gol
            Vector3 zonalAnchor = Vector3.Lerp(_formationAnchor, ballPos, 0.32f);
            Vector3 coverPos = Vector3.Lerp(zonalAnchor, ownGoal, 0.22f);

            coverPos.x = Mathf.Clamp(coverPos.x, -13.8f, 13.8f);
            coverPos.z = Mathf.Clamp(coverPos.z, -7.8f, 7.8f);

            MoveTowardsPointWithSeparation(coverPos, 1.2f, false);
        }

        private void MoveTowardsPointWithSeparation(Vector3 targetPoint, float stopRadius, bool allowSprint)
        {
            Vector3 delta = targetPoint - transform.position;
            delta.y = 0f;

            Vector3 separation = ComputeTeammateSeparation();
            Vector3 desiredDir = delta.magnitude > stopRadius ? delta.normalized : Vector3.zero;
            Vector3 combined = desiredDir + separation * teammateSeparationWeight;

            if (combined.sqrMagnitude < 0.04f)
            {
                _agent.SetAICommands(Vector2.zero, false, false);
                return;
            }

            Vector2 moveInput = new Vector2(combined.x, combined.z).normalized * aiMoveScale;
            _agent.SetAICommands(moveInput, allowSprint && delta.magnitude > 5.5f, false);
        }

        private Vector3 ComputeTeammateSeparation()
        {
            IReadOnlyList<PlayerAgent> teammates = GetTeamOutfieldList(_agent.Team);
            Vector3 push = Vector3.zero;

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent mate = teammates[i];
                if (mate == null || mate == _agent || mate.Team != _agent.Team || mate.IsGoalkeeper) continue;
                if (!mate.gameObject.activeInHierarchy) continue;

                Vector3 away = transform.position - mate.transform.position;
                away.y = 0f;
                float dist = away.magnitude;

                if (dist > 0.001f && dist < teammateSeparationRadius)
                {
                    float weight = (teammateSeparationRadius - dist) / teammateSeparationRadius;
                    push += (away / dist) * weight;
                }
            }

            return push;
        }

        private bool IsOpponentPressingAhead(Vector3 forwardDir, float radius)
        {
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);

            for (int i = 0; i < opponents.Count; i++)
            {
                PlayerAgent opp = opponents[i];
                if (opp == null || opp.Team == _agent.Team || opp.IsGoalkeeper || opp.IsStunned) continue;
                if (!opp.gameObject.activeInHierarchy) continue;

                Vector3 toOpp = opp.transform.position - transform.position;
                toOpp.y = 0f;
                float dist = toOpp.magnitude;

                if (dist <= radius && dist > 0.01f && Vector3.Dot(forwardDir, toOpp / dist) > 0.25f)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryFindBestPassDirection(bool emergencyPass, out Vector3 passDir)
        {
            passDir = Vector3.zero;
            IReadOnlyList<PlayerAgent> teammates = GetTeamOutfieldList(_agent.Team);
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);

            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;
            float bestScore = emergencyPass ? -2f : 1.8f;
            Transform bestTarget = null;

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent mate = teammates[i];
                if (mate == null || mate == _agent || mate.Team != _agent.Team || mate.IsGoalkeeper || mate.IsStunned) continue;
                if (!mate.gameObject.activeInHierarchy) continue;

                Vector3 toMate = mate.transform.position - transform.position;
                toMate.y = 0f;
                float dist = toMate.magnitude;

                if (dist < 3.0f || dist > 19.0f) continue;

                float forwardGain = (mate.transform.position.x - transform.position.x) * attackDir;
                if (!emergencyPass && forwardGain < 1.5f) continue;

                // Penaliza companheiros marcados de perto
                float nearestOppDist = 10f;
                for (int j = 0; j < opponents.Count; j++)
                {
                    PlayerAgent opp = opponents[j];
                    if (opp == null || opp.Team == _agent.Team || !opp.gameObject.activeInHierarchy) continue;

                    float d = Vector3.Distance(mate.transform.position, opp.transform.position);
                    if (d < nearestOppDist) nearestOppDist = d;
                }

                float score = forwardGain * 0.8f + Mathf.Min(nearestOppDist, 5f) * 0.7f - dist * 0.12f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTarget = mate.transform;
                }
            }

            if (bestTarget == null) return false;

            Vector3 dir = bestTarget.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return false;

            passDir = dir.normalized;
            return true;
        }

        private bool IsClosestOutfieldTeammateToBall()
        {
            float myDistSqr = (ball.transform.position - transform.position).sqrMagnitude;
            IReadOnlyList<PlayerAgent> teammates = GetTeamOutfieldList(_agent.Team);

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent other = teammates[i];
                if (other == null || other == _agent || other.Team != _agent.Team || other.IsGoalkeeper) continue;
                if (!other.gameObject.activeInHierarchy || other.IsStunned) continue;

                float otherDistSqr = (ball.transform.position - other.transform.position).sqrMagnitude;
                if (otherDistSqr + 0.25f < myDistSqr)
                {
                    return false;
                }
            }

            return true;
        }

        private IReadOnlyList<PlayerAgent> GetTeamOutfieldList(TeamSide team)
        {
            if (TeamRosterManager.Instance != null)
            {
                return TeamRosterManager.Instance.GetOutfieldPlayers(team);
            }

            return FindObjectsByType<PlayerAgent>();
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