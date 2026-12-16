using System.Collections.Generic;
using UnityEngine;
using Showtime7.Ball;
using Showtime7.Input;
using Showtime7.Player;
using Showtime7.UI;

namespace Showtime7.Core
{
    [DefaultExecutionOrder(-45)]
    public class HumanTeamController : MonoBehaviour
    {
        [Header("Configuração do Time Humano")]
        [SerializeField] private TeamSide humanTeam = TeamSide.Home;
        [SerializeField] private BallController ball;
        [SerializeField] private ArenaCameraController arenaCamera;
        [SerializeField] private SkillFeedbackUI skillFeedbackUI;

        private readonly List<PlayerAgent> _outfieldPlayers = new List<PlayerAgent>();
        private Showtime7InputActions _input;
        private PlayerAgent _activePlayer;

        public PlayerAgent ActivePlayer => _activePlayer;

        private void Awake()
        {
            _input = new Showtime7InputActions();
        }

        private void Start()
        {
            if (ball == null) ball = FindAnyObjectByType<BallController>();
            if (arenaCamera == null) arenaCamera = FindAnyObjectByType<ArenaCameraController>();
            if (skillFeedbackUI == null) skillFeedbackUI = FindAnyObjectByType<SkillFeedbackUI>();

            RefreshRoster();

            if (ball != null)
            {
                ball.OnPossessionChanged += HandleBallPossessionChanged;
            }

            if (TeamRosterManager.Instance != null)
            {
                TeamRosterManager.Instance.OnRosterChanged += HandleRosterChanged;
            }
        }

        private void OnEnable()
        {
            _input.Gameplay.Enable();
        }

        private void OnDisable()
        {
            _input.Gameplay.Disable();
        }

        private void OnDestroy()
        {
            if (ball != null)
            {
                ball.OnPossessionChanged -= HandleBallPossessionChanged;
            }

            if (TeamRosterManager.Instance != null)
            {
                TeamRosterManager.Instance.OnRosterChanged -= HandleRosterChanged;
            }

            _input?.Dispose();
        }

        private void Update()
        {
            if (_outfieldPlayers.Count <= 1) return;

            if (_input.Gameplay.SwitchPlayer.WasPressedThisFrame())
            {
                // Evita trocar por acidente enquanto o jogador ativo está conduzindo (LB também faz Elástico)
                if (ball != null && _activePlayer != null && ball.CurrentOwner == _activePlayer.transform)
                {
                    return;
                }

                SwitchToBestCandidate();
            }
        }

        public void RefreshRoster()
        {
            _outfieldPlayers.Clear();

            IReadOnlyList<PlayerAgent> source = TeamRosterManager.Instance != null
                ? TeamRosterManager.Instance.GetOutfieldPlayers(humanTeam)
                : FindObjectsByType<PlayerAgent>();

            PlayerAgent initialHuman = null;

            for (int i = 0; i < source.Count; i++)
            {
                PlayerAgent agent = source[i];
                if (agent == null || agent.Team != humanTeam || agent.IsGoalkeeper) continue;

                _outfieldPlayers.Add(agent);
                if (agent.gameObject.activeInHierarchy && agent.IsHumanControlled && initialHuman == null)
                {
                    initialHuman = agent;
                }
            }

            if (initialHuman == null)
            {
                for (int i = 0; i < _outfieldPlayers.Count; i++)
                {
                    if (_outfieldPlayers[i].gameObject.activeInHierarchy)
                    {
                        initialHuman = _outfieldPlayers[i];
                        break;
                    }
                }
            }

            if (initialHuman != null)
            {
                SetActivePlayer(initialHuman);
            }
        }

        public void SetActivePlayer(PlayerAgent target)
        {
            if (target == null || target.IsGoalkeeper || target.Team != humanTeam || !target.gameObject.activeInHierarchy)
            {
                return;
            }

            _activePlayer = target;

            for (int i = 0; i < _outfieldPlayers.Count; i++)
            {
                PlayerAgent agent = _outfieldPlayers[i];
                if (agent == null) continue;
                agent.SetControlMode(agent == _activePlayer ? ControlMode.Human : ControlMode.AI);
            }

            if (arenaCamera != null)
            {
                arenaCamera.SetPlayerTarget(_activePlayer.transform);
            }

            if (skillFeedbackUI != null && _activePlayer.TryGetComponent(out PlayerSkillMoves skills))
            {
                skillFeedbackUI.SetPlayerSkills(skills);
            }
        }

        private void HandleRosterChanged(TeamSide changedTeam)
        {
            if (changedTeam != humanTeam) return;

            if (_activePlayer == null || !_activePlayer.gameObject.activeInHierarchy)
            {
                RefreshRoster();
            }
        }

        private void HandleBallPossessionChanged(Transform previousOwner, Transform newOwner)
        {
            if (newOwner == null) return;
            if (!newOwner.TryGetComponent(out PlayerAgent ownerAgent)) return;

            if (ownerAgent.Team == humanTeam && !ownerAgent.IsGoalkeeper && ownerAgent != _activePlayer)
            {
                SetActivePlayer(ownerAgent);
            }
        }

        private void SwitchToBestCandidate()
        {
            Vector3 referencePos = ball != null ? ball.transform.position : Vector3.zero;
            PlayerAgent bestCandidate = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < _outfieldPlayers.Count; i++)
            {
                PlayerAgent candidate = _outfieldPlayers[i];
                if (candidate == null || candidate == _activePlayer || !candidate.gameObject.activeInHierarchy) continue;

                float dist = Vector3.Distance(candidate.transform.position, referencePos);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestCandidate = candidate;
                }
            }

            if (bestCandidate != null)
            {
                SetActivePlayer(bestCandidate);
            }
        }
    }
}