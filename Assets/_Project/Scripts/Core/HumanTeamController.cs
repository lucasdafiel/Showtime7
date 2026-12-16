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
            PlayerAgent[] allAgents = FindObjectsByType<PlayerAgent>(FindObjectsSortMode.None);

            PlayerAgent initialHuman = null;

            foreach (PlayerAgent agent in allAgents)
            {
                if (agent.Team != humanTeam || agent.IsGoalkeeper) continue;

                _outfieldPlayers.Add(agent);
                if (agent.IsHumanControlled && initialHuman == null)
                {
                    initialHuman = agent;
                }
            }

            if (initialHuman == null && _outfieldPlayers.Count > 0)
            {
                initialHuman = _outfieldPlayers[0];
            }

            if (initialHuman != null)
            {
                SetActivePlayer(initialHuman);
            }
        }

        public void SetActivePlayer(PlayerAgent target)
        {
            if (target == null || target.IsGoalkeeper || target.Team != humanTeam) return;

            _activePlayer = target;

            foreach (PlayerAgent agent in _outfieldPlayers)
            {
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

        private void HandleBallPossessionChanged(Transform previousOwner, Transform newOwner)
        {
            if (newOwner == null) return;
            if (!newOwner.TryGetComponent(out PlayerAgent ownerAgent)) return;

            // Troca automática ao receber um passe ou retomar a bola com um companheiro de linha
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

            foreach (PlayerAgent candidate in _outfieldPlayers)
            {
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