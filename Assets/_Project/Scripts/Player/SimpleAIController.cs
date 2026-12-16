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

        [Header("Dimensões da Arena (Metade X, Metade Z)")]
        [SerializeField] private Vector2 arenaHalfExtents = new Vector2(25f, 14f);

        [Header("Balanceamento Humano")]
        [SerializeField] private float aiMoveScale = 0.88f;
        [SerializeField] private float kickoffReactionDelay = 0.40f;
        [SerializeField] private float aimInaccuracyZ = 1.35f;

        [Header("Ataque, Passe e Finalização")]
        [SerializeField] private float shootRange = 13.5f;
        [SerializeField] private float shootChargeDuration = 0.34f;
        [SerializeField] private float shootCooldown = 1.45f;
        [SerializeField] private float aiPassCooldown = 0.95f;
        [SerializeField] private float pressurePassDistance = 3.2f;
        [SerializeField] private float passLaneBlockRadius = 1.35f;
        [SerializeField] private float sprintDistanceThreshold = 6.5f;

        [Header("Movimentação Tática e Desmarque")]
        [SerializeField] private float decisionInterval = 0.22f;
        [SerializeField] private float spaceSampleRadius = 3.6f;
        [SerializeField] private float markingZoneRadius = 9.5f;
        [SerializeField] private float teammateSeparationRadius = 3.2f;
        [SerializeField] private float teammateSeparationWeight = 0.65f;

        [Header("Defesa")]
        [SerializeField] private float tackleTriggerDistance = 1.95f;
        [SerializeField] private float tackleDecisionCooldown = 1.1f;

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
        private float _decisionTimer;
        private float _currentAimZ;
        private Vector3 _cachedTacticalTarget;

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

            _cachedTacticalTarget = _formationAnchor;
            // Deslocamento inicial aleatório evita que todas as 12 IAs recalculem pontos no mesmo frame
            _decisionTimer = Random.Range(0f, decisionInterval);
            _reactionTimer = kickoffReactionDelay;
        }

        public void ConfigureTacticalSlot(Vector3 anchorPosition, TacticalRole role)
        {
            _formationAnchor = anchorPosition;
            _role = role;
            _hasConfiguredSlot = true;
            _cachedTacticalTarget = anchorPosition;
        }

        public void TriggerKickoffDelay()
        {
            _reactionTimer = kickoffReactionDelay;
            _isChargingShot = false;
            _shotChargeTimer = 0f;
            _cachedTacticalTarget = _formationAnchor;
        }

        private void Update()
        {
            if (_agent.IsHumanControlled || _agent.IsGoalkeeper || ball == null) return;

            if (_shotCooldownTimer > 0f) _shotCooldownTimer -= Time.deltaTime;
            if (_passCooldownTimer > 0f) _passCooldownTimer -= Time.deltaTime;
            if (_tackleDecisionTimer > 0f) _tackleDecisionTimer -= Time.deltaTime;
            if (_decisionTimer > 0f) _decisionTimer -= Time.deltaTime;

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
                RunAttackWithBall();
                return;
            }

            _isChargingShot = false;
            _shotChargeTimer = 0f;

            bool teamHasBall = ball.HasOwner && ball.CurrentOwnerTeam == _agent.Team;
            if (teamHasBall)
            {
                RunIntelligentOffensiveSupport();
                return;
            }

            // Bola livre ou do adversário: o mais próximo pressiona; os demais marcam adversários livres ou fecham zona
            if (IsClosestOutfieldTeammateToBall())
            {
                RunDefensePress();
            }
            else
            {
                RunIntelligentDefenseMarking();
            }
        }

        private void RunAttackWithBall()
        {
            Vector3 goalPos = GetOpponentGoalPosition();
            Vector3 toGoal = new Vector3(goalPos.x - transform.position.x, 0f, _currentAimZ - transform.position.z);
            float distToGoal = toGoal.magnitude;
            Vector3 dirToGoal = distToGoal > 0.01f ? toGoal / distToGoal : transform.forward;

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

            bool underPressure = TryGetNearestThreatAhead(dirToGoal, pressurePassDistance, out Vector3 threatPos);

            // Chuta se estiver em alcance, em ângulo decente e sem marcador colado na frente
            bool goodShootingAngle = Mathf.Abs(transform.position.z) < 8.5f;
            if (distToGoal <= shootRange && goodShootingAngle && _shotCooldownTimer <= 0f && !underPressure)
            {
                _currentAimZ = ChooseOpenGoalCornerZ();
                _isChargingShot = true;
                _shotChargeTimer = 0f;

                Vector3 aimVec = new Vector3(goalPos.x - transform.position.x, 0f, _currentAimZ - transform.position.z).normalized;
                _agent.SetAICommands(new Vector2(aimVec.x, aimVec.z) * aiMoveScale, false, true);
                return;
            }

            // Procura passe inteligente sob pressão ou para acionar companheiro livre em profundidade
            if (_passCooldownTimer <= 0f && (underPressure || distToGoal > shootRange - 1.5f))
            {
                if (TryFindSmartPassDirection(underPressure, out Vector3 passDir))
                {
                    _agent.SetAICommands(new Vector2(passDir.x, passDir.z), false, false);
                    _agent.TriggerAIPass();
                    _passCooldownTimer = aiPassCooldown;
                    return;
                }
            }

            // Condução inteligente: se houver marcador na frente, abre diagonal para o lado livre em vez de bater de frente
            Vector3 carryDir = dirToGoal;
            if (underPressure)
            {
                Vector3 sideVec = Vector3.Cross(Vector3.up, dirToGoal).normalized;
                float threatSide = Vector3.Dot(threatPos - transform.position, sideVec);
                float evadeSign = threatSide >= 0f ? -1f : 1f;
                carryDir = (dirToGoal * 0.65f + sideVec * evadeSign * 0.75f).normalized;
            }

            Vector2 moveInput = new Vector2(carryDir.x, carryDir.z) * aiMoveScale;
            bool shouldSprint = distToGoal > sprintDistanceThreshold && !underPressure;
            _agent.SetAICommands(moveInput, shouldSprint, false);
        }

        private void RunIntelligentOffensiveSupport()
        {
            if (_decisionTimer <= 0f)
            {
                _decisionTimer = decisionInterval;
                Vector3 idealBase = ComputeDynamicAttackBase();
                _cachedTacticalTarget = FindBestOpenSpaceAround(idealBase, ball.transform.position);
            }

            // Sprinta se estiver muito atrasado em relação ao bloco de ataque (ex.: contra-ataque)
            float distToTarget = Vector3.Distance(transform.position, _cachedTacticalTarget);
            MoveTowardsPointWithSeparation(_cachedTacticalTarget, 1.3f, distToTarget > 6.5f);
        }

        private Vector3 ComputeDynamicAttackBase()
        {
            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;
            Vector3 ballPos = ball.transform.position;
            float maxPlayX = arenaHalfExtents.x - 3.2f;
            float maxPlayZ = arenaHalfExtents.y - 1.8f;

            // Mede o quanto o ataque avançou na quadra (-1 = própria área, +1 = área adversária)
            float attackProgress = Mathf.Clamp((ballPos.x * attackDir) / arenaHalfExtents.x, -1f, 1f);
            bool inFinalThird = attackProgress > 0.30f;

            float targetX;
            float targetZ;

            switch (_role)
            {
                case TacticalRole.Pivo:
                    // Ataca a última linha e entra em diagonal no segundo pau quando a bola chega na ponta
                    targetX = Mathf.Clamp(ballPos.x + attackDir * (inFinalThird ? 6.5f : 10.0f), -maxPlayX, maxPlayX);
                    targetZ = inFinalThird
                        ? (ballPos.z >= 0f ? -3.4f : 3.4f)
                        : Mathf.Clamp(-ballPos.z * 0.45f, -5.5f, 5.5f);
                    break;

                case TacticalRole.AlaLeft:
                case TacticalRole.AlaRight:
                    float wingSign = _role == TacticalRole.AlaLeft ? 1f : -1f;
                    bool ballOnMyWing = Mathf.Sign(ballPos.z) == wingSign && Mathf.Abs(ballPos.z) > 3.0f;

                    if (inFinalThird && !ballOnMyWing)
                    {
                        // Ala oposto faz o facão para dentro da área buscando finalização
                        targetX = Mathf.Clamp(ballPos.x + attackDir * 4.5f, -maxPlayX, maxPlayX);
                        targetZ = wingSign * 4.2f;
                    }
                    else
                    {
                        // Dá amplitude rente à parede para abrir a defesa e criar corredor de tabela
                        targetX = Mathf.Clamp(ballPos.x + attackDir * (ballOnMyWing ? 7.5f : 5.5f), -maxPlayX, maxPlayX);
                        targetZ = wingSign * (maxPlayZ - 1.2f);
                    }
                    break;

                case TacticalRole.Meia:
                    // Sempre oferece opção de triangulação no entrelinhas ou na entrada da área (rebote / passe de trás)
                    targetX = inFinalThird
                        ? Mathf.Clamp(ballPos.x - attackDir * 4.8f, -maxPlayX, maxPlayX)
                        : Mathf.Clamp(ballPos.x + attackDir * 3.8f, -maxPlayX, maxPlayX);
                    targetZ = Mathf.Clamp(-ballPos.z * 0.55f, -6.5f, 6.5f);
                    break;

                case TacticalRole.FixoLeft:
                case TacticalRole.FixoRight:
                    // Sobe em bloco até o meio-campo para dar saída segura e evitar o buraco visto no vídeo
                    float fixoSign = _role == TacticalRole.FixoLeft ? 1f : -1f;
                    float lineX = Mathf.Lerp(-12.5f * attackDir, 4.0f * attackDir, (attackProgress + 1f) * 0.5f);
                    targetX = Mathf.Clamp(Mathf.Min(lineX * attackDir, (ballPos.x * attackDir) - 6.5f) * attackDir, -maxPlayX, maxPlayX);
                    targetZ = fixoSign * 5.8f;
                    break;

                default:
                    targetX = ballPos.x;
                    targetZ = _formationAnchor.z;
                    break;
            }

            return ClampToPlayableArea(new Vector3(targetX, 0f, targetZ));
        }

        private Vector3 FindBestOpenSpaceAround(Vector3 center, Vector3 ballPos)
        {
            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;
            Vector3 bestSpot = center;
            float bestScore = float.MinValue;

            // 5 amostras rápidas (centro + 4 deslocamentos) para fugir da sombra do marcador
            for (int i = 0; i < 5; i++)
            {
                Vector3 candidate = i switch
                {
                    0 => center,
                    1 => center + new Vector3(attackDir * spaceSampleRadius, 0f, 0f),
                    2 => center + new Vector3(0f, 0f, spaceSampleRadius),
                    3 => center + new Vector3(0f, 0f, -spaceSampleRadius),
                    _ => center + new Vector3(-attackDir * (spaceSampleRadius * 0.7f), 0f, 0f)
                };

                candidate = ClampToPlayableArea(candidate);

                float nearestOpp = GetDistanceToNearestOpponent(candidate);
                float nearestMate = GetDistanceToNearestTeammate(candidate);
                bool cleanPassLane = IsPassLaneClear(ballPos, candidate);

                float score = Mathf.Min(nearestOpp, 7.5f) * 1.4f
                            + Mathf.Min(nearestMate, 5.5f) * 0.8f
                            + (cleanPassLane ? 4.0f : -2.5f)
                            - Vector3.Distance(candidate, center) * 0.25f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestSpot = candidate;
                }
            }

            return bestSpot;
        }

        private void RunDefensePress()
        {
            Vector3 targetPos = ball.transform.position;

            // Fecha o ângulo entre a bola e o próprio gol ao pressionar o portador
            if (ball.HasOwner && ball.CurrentOwnerTeam != _agent.Team)
            {
                Vector3 ownGoal = GetOwnGoalPosition();
                Vector3 toGoal = (ownGoal - targetPos).normalized;
                targetPos += toGoal * 0.65f;
            }

            Vector3 toTarget = targetPos - transform.position;
            toTarget.y = 0f;

            float distToTarget = toTarget.magnitude;
            Vector3 dir = distToTarget > 0.01f ? toTarget / distToTarget : Vector3.zero;
            Vector2 moveInput = new Vector2(dir.x, dir.z) * aiMoveScale;

            bool shouldSprint = distToTarget > 4.5f;
            _agent.SetAICommands(moveInput, shouldSprint, false);

            float distToBall = Vector3.Distance(transform.position, ball.transform.position);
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

        private void RunIntelligentDefenseMarking()
        {
            if (_decisionTimer <= 0f)
            {
                _decisionTimer = decisionInterval;
                _cachedTacticalTarget = ComputeDefenseTarget();
            }

            float dist = Vector3.Distance(transform.position, _cachedTacticalTarget);
            MoveTowardsPointWithSeparation(_cachedTacticalTarget, 1.15f, dist > 7.5f);
        }

        private Vector3 ComputeDefenseTarget()
        {
            Vector3 ownGoal = GetOwnGoalPosition();
            Vector3 ballPos = ball.transform.position;
            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;

            // Zona defensiva dinâmica: acompanha a altura da bola sem recuar todo mundo para a pequena área
            float ballProgress = Mathf.Clamp((ballPos.x * attackDir) / arenaHalfExtents.x, -1f, 1f);
            float zonalShiftX = ballProgress * 7.5f * attackDir;
            Vector3 dynamicZoneCenter = ClampToPlayableArea(new Vector3(
                _formationAnchor.x + zonalShiftX,
                0f,
                Mathf.Lerp(_formationAnchor.z, ballPos.z, 0.28f)
            ));

            // Procura um atacante adversário perigoso perto da zona para fazer marcação encaixada (lado do gol)
            PlayerAgent markTarget = FindOpponentToMark(dynamicZoneCenter);
            if (markTarget != null)
            {
                Vector3 oppPos = markTarget.transform.position;
                Vector3 toOwnGoal = ownGoal - oppPos;
                toOwnGoal.y = 0f;

                if (toOwnGoal.sqrMagnitude > 0.01f)
                {
                    Vector3 goalSidePos = oppPos + toOwnGoal.normalized * 2.2f;
                    return ClampToPlayableArea(goalSidePos);
                }
            }

            // Se não há ninguém na sua zona, compacta fechando o funil em direção ao gol
            Vector3 coverPos = Vector3.Lerp(dynamicZoneCenter, ownGoal, 0.18f);
            return ClampToPlayableArea(coverPos);
        }

        private PlayerAgent FindOpponentToMark(Vector3 zoneCenter)
        {
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);

            PlayerAgent bestOpp = null;
            float bestDist = markingZoneRadius;

            for (int i = 0; i < opponents.Count; i++)
            {
                PlayerAgent opp = opponents[i];
                if (opp == null || opp.Team == _agent.Team || opp.IsGoalkeeper || !opp.gameObject.activeInHierarchy) continue;
                if (ball.HasOwner && ball.CurrentOwner == opp.transform) continue;

                float distToZone = Vector3.Distance(zoneCenter, opp.transform.position);
                if (distToZone < bestDist)
                {
                    bestDist = distToZone;
                    bestOpp = opp;
                }
            }

            return bestOpp;
        }

        private float ChooseOpenGoalCornerZ()
        {
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            PlayerAgent rivalGk = TeamRosterManager.Instance != null
                ? TeamRosterManager.Instance.GetGoalkeeper(rivalTeam)
                : null;

            // Mira no canto oposto ao posicionamento atual do goleiro, com margem humana de erro
            float preferredCorner = (rivalGk != null && rivalGk.transform.position.z >= 0f) ? -1.75f : 1.75f;
            float jitter = Random.Range(-aimInaccuracyZ * 0.5f, aimInaccuracyZ * 0.5f);
            return Mathf.Clamp(preferredCorner + jitter, -2.2f, 2.2f);
        }

        private bool TryFindSmartPassDirection(bool emergencyPass, out Vector3 passDir)
        {
            passDir = Vector3.zero;
            IReadOnlyList<PlayerAgent> teammates = GetTeamOutfieldList(_agent.Team);

            float attackDir = _agent.Team == TeamSide.Home ? 1f : -1f;
            float bestScore = emergencyPass ? -1.5f : 3.0f;
            Transform bestTarget = null;

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent mate = teammates[i];
                if (mate == null || mate == _agent || mate.Team != _agent.Team || mate.IsGoalkeeper || mate.IsStunned) continue;
                if (!mate.gameObject.activeInHierarchy) continue;

                Vector3 toMate = mate.transform.position - transform.position;
                toMate.y = 0f;
                float dist = toMate.magnitude;

                if (dist < 4.0f || dist > 26.0f) continue;

                // Evita chutar passe direto no pé de um adversário que está cortando a linha
                if (!IsPassLaneClear(transform.position, mate.transform.position)) continue;

                float forwardGain = (mate.transform.position.x - transform.position.x) * attackDir;
                if (!emergencyPass && forwardGain < 2.0f) continue;

                float nearestOppDist = GetDistanceToNearestOpponent(mate.transform.position);
                float score = forwardGain * 0.85f + Mathf.Min(nearestOppDist, 6.5f) * 1.1f - dist * 0.10f;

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

        private bool IsPassLaneClear(Vector3 from, Vector3 to)
        {
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);

            Vector3 seg = to - from;
            seg.y = 0f;
            float segLenSqr = seg.sqrMagnitude;
            if (segLenSqr < 0.01f) return true;

            float blockRadiusSqr = passLaneBlockRadius * passLaneBlockRadius;

            for (int i = 0; i < opponents.Count; i++)
            {
                PlayerAgent opp = opponents[i];
                if (opp == null || opp.Team == _agent.Team || !opp.gameObject.activeInHierarchy) continue;

                Vector3 toOpp = opp.transform.position - from;
                toOpp.y = 0f;

                float t = Mathf.Clamp01(Vector3.Dot(toOpp, seg) / segLenSqr);
                if (t < 0.08f || t > 0.92f) continue;

                Vector3 closestPoint = from + seg * t;
                Vector3 diff = opp.transform.position - closestPoint;
                diff.y = 0f;

                if (diff.sqrMagnitude < blockRadiusSqr)
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryGetNearestThreatAhead(Vector3 forwardDir, float radius, out Vector3 threatPos)
        {
            threatPos = Vector3.zero;
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);

            float closestDist = radius;
            bool found = false;

            for (int i = 0; i < opponents.Count; i++)
            {
                PlayerAgent opp = opponents[i];
                if (opp == null || opp.Team == _agent.Team || opp.IsGoalkeeper || opp.IsStunned) continue;
                if (!opp.gameObject.activeInHierarchy) continue;

                Vector3 toOpp = opp.transform.position - transform.position;
                toOpp.y = 0f;
                float dist = toOpp.magnitude;

                if (dist < closestDist && dist > 0.01f && Vector3.Dot(forwardDir, toOpp / dist) > 0.2f)
                {
                    closestDist = dist;
                    threatPos = opp.transform.position;
                    found = true;
                }
            }

            return found;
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
            _agent.SetAICommands(moveInput, allowSprint, false);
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

        private float GetDistanceToNearestOpponent(Vector3 point)
        {
            TeamSide rivalTeam = _agent.Team == TeamSide.Home ? TeamSide.Away : TeamSide.Home;
            IReadOnlyList<PlayerAgent> opponents = GetTeamOutfieldList(rivalTeam);
            float nearest = 20f;

            for (int i = 0; i < opponents.Count; i++)
            {
                PlayerAgent opp = opponents[i];
                if (opp == null || opp.Team == _agent.Team || !opp.gameObject.activeInHierarchy) continue;

                float d = Vector3.Distance(point, opp.transform.position);
                if (d < nearest) nearest = d;
            }

            return nearest;
        }

        private float GetDistanceToNearestTeammate(Vector3 point)
        {
            IReadOnlyList<PlayerAgent> teammates = GetTeamOutfieldList(_agent.Team);
            float nearest = 20f;

            for (int i = 0; i < teammates.Count; i++)
            {
                PlayerAgent mate = teammates[i];
                if (mate == null || mate == _agent || mate.Team != _agent.Team || mate.IsGoalkeeper) continue;
                if (!mate.gameObject.activeInHierarchy) continue;

                float d = Vector3.Distance(point, mate.transform.position);
                if (d < nearest) nearest = d;
            }

            return nearest;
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

        private Vector3 ClampToPlayableArea(Vector3 pos)
        {
            float limitX = arenaHalfExtents.x - 2.6f;
            float limitZ = arenaHalfExtents.y - 1.6f;
            return new Vector3(
                Mathf.Clamp(pos.x, -limitX, limitX),
                0f,
                Mathf.Clamp(pos.z, -limitZ, limitZ)
            );
        }

        private Vector3 GetOpponentGoalPosition()
        {
            float goalX = arenaHalfExtents.x - 0.5f;
            return _agent.Team == TeamSide.Home
                ? new Vector3(goalX, 0f, 0f)
                : new Vector3(-goalX, 0f, 0f);
        }

        private Vector3 GetOwnGoalPosition()
        {
            float goalX = arenaHalfExtents.x - 1.5f;
            return _agent.Team == TeamSide.Home
                ? new Vector3(-goalX, 0f, 0f)
                : new Vector3(goalX, 0f, 0f);
        }
    }
}