using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Scripting.LifecycleManagement;
using Showtime7.Ball;
using Showtime7.Player;

namespace Showtime7.Core
{
    public enum TacticalRole
    {
        Goalkeeper,
        Pivo,
        AlaLeft,
        AlaRight,
        Meia,
        FixoLeft,
        FixoRight
    }

    // Roda antes de HumanTeamController (-45) e demais scripts para os 14 atletas já existirem no Start()
    [DefaultExecutionOrder(-100)]
    [NoAutoStaticsCleanup]
    public class TeamRosterManager : MonoBehaviour
    {
        private struct SpawnSlot
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public TacticalRole Role;
            public bool IsGoalkeeper;
            public int SlotOrder;
        }

        private readonly struct FormationBlueprint
        {
            public readonly TacticalRole Role;
            public readonly Vector3 HomePosition;
            public readonly string Label;

            public FormationBlueprint(TacticalRole role, Vector3 homePosition, string label)
            {
                Role = role;
                HomePosition = homePosition;
                Label = label;
            }
        }

        // Ordem dos slots preparada para Drop-In (1->6), Showtime (1v1/2v2/3v3) e Drop-Out (5->1)
        private static readonly FormationBlueprint[] OutfieldBlueprints =
        {
            new FormationBlueprint(TacticalRole.Pivo,      new Vector3(-2.8f,  1f,  0.0f), "Pivo"),
            new FormationBlueprint(TacticalRole.AlaLeft,   new Vector3(-5.5f,  1f,  5.2f), "AlaL"),
            new FormationBlueprint(TacticalRole.AlaRight,  new Vector3(-5.5f,  1f, -5.2f), "AlaR"),
            new FormationBlueprint(TacticalRole.Meia,      new Vector3(-8.0f,  1f,  0.0f), "Meia"),
            new FormationBlueprint(TacticalRole.FixoLeft,  new Vector3(-11.5f, 1f,  3.6f), "FixoL"),
            new FormationBlueprint(TacticalRole.FixoRight, new Vector3(-11.5f, 1f, -3.6f), "FixoR")
        };

        private static readonly Vector3 HomeGoalkeeperPos = new Vector3(-15.4f, 1f, 0f);

        public static TeamRosterManager Instance { get; private set; }

        public event Action<TeamSide> OnRosterChanged;

        [Header("Prefab e Materiais")]
        [SerializeField] private GameObject playerPrefab;
        [SerializeField] private Material homeMaterial;
        [SerializeField] private Material awayMaterial;
        [SerializeField] private Material goalkeeperMaterial;

        [Header("Configuração da Partida")]
        [Range(1, 6)]
        [SerializeField] private int startingOutfieldPerTeam = 6;
        [SerializeField] private bool autoSpawnOnAwake = true;

        private readonly List<PlayerAgent> _homeOutfield = new List<PlayerAgent>(6);
        private readonly List<PlayerAgent> _awayOutfield = new List<PlayerAgent>(6);
        private readonly Dictionary<PlayerAgent, SpawnSlot> _spawnSlots = new Dictionary<PlayerAgent, SpawnSlot>(14);

        private PlayerAgent _homeGoalkeeper;
        private PlayerAgent _awayGoalkeeper;
        private Transform _teamsRoot;

        public IReadOnlyList<PlayerAgent> GetOutfieldPlayers(TeamSide team)
        {
            return team == TeamSide.Home ? _homeOutfield : _awayOutfield;
        }

        public PlayerAgent GetGoalkeeper(TeamSide team)
        {
            return team == TeamSide.Home ? _homeGoalkeeper : _awayGoalkeeper;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (autoSpawnOnAwake && playerPrefab != null)
            {
                SpawnFullTeams();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void SpawnFullTeams()
        {
            if (playerPrefab == null)
            {
                Debug.LogError("[TeamRosterManager] Arraste o Prefab 'Player' no Inspector antes de dar Play.");
                return;
            }

            ClearExistingTeams();

            GameObject container = new GameObject("Teams_Container");
            container.transform.SetParent(transform, false);
            _teamsRoot = container.transform;

            SpawnTeam(TeamSide.Home, homeMaterial);
            SpawnTeam(TeamSide.Away, awayMaterial);

            OnRosterChanged?.Invoke(TeamSide.Home);
            OnRosterChanged?.Invoke(TeamSide.Away);
        }

        public void SetActiveOutfieldCount(TeamSide team, int targetCount)
        {
            List<PlayerAgent> list = team == TeamSide.Home ? _homeOutfield : _awayOutfield;
            int clamped = Mathf.Clamp(targetCount, 0, list.Count);
            BallController ball = FindAnyObjectByType<BallController>();

            for (int i = 0; i < list.Count; i++)
            {
                PlayerAgent agent = list[i];
                if (agent == null) continue;

                bool shouldBeActive = i < clamped;
                if (agent.gameObject.activeSelf == shouldBeActive) continue;

                if (!shouldBeActive && ball != null && ball.CurrentOwner == agent.transform)
                {
                    ball.ReleasePossession();
                }

                agent.gameObject.SetActive(shouldBeActive);

                if (shouldBeActive && _spawnSlots.TryGetValue(agent, out SpawnSlot slot))
                {
                    ResetSingleAgent(agent, slot);
                }
            }

            OnRosterChanged?.Invoke(team);
        }

        public void ResetAllPlayersToFormation()
        {
            foreach (KeyValuePair<PlayerAgent, SpawnSlot> entry in _spawnSlots)
            {
                PlayerAgent agent = entry.Key;
                if (agent == null || !agent.gameObject.activeInHierarchy) continue;

                ResetSingleAgent(agent, entry.Value);
            }
        }

        [ContextMenu("Testar Formação 1v1 (+ Goleiros)")]
        private void DebugSet1v1()
        {
            SetActiveOutfieldCount(TeamSide.Home, 1);
            SetActiveOutfieldCount(TeamSide.Away, 1);
            ResetAllPlayersToFormation();
        }

        [ContextMenu("Testar Formação 3v3 (+ Goleiros)")]
        private void DebugSet3v3()
        {
            SetActiveOutfieldCount(TeamSide.Home, 3);
            SetActiveOutfieldCount(TeamSide.Away, 3);
            ResetAllPlayersToFormation();
        }

        [ContextMenu("Testar Formação 7v7 Completa")]
        private void DebugSet7v7()
        {
            SetActiveOutfieldCount(TeamSide.Home, 6);
            SetActiveOutfieldCount(TeamSide.Away, 6);
            ResetAllPlayersToFormation();
        }

        private void SpawnTeam(TeamSide team, Material outfieldMaterial)
        {
            bool isHome = team == TeamSide.Home;
            Quaternion facingRot = Quaternion.LookRotation(isHome ? Vector3.right : Vector3.left);

            // 1. Goleiro
            Vector3 gkPos = isHome ? HomeGoalkeeperPos : new Vector3(-HomeGoalkeeperPos.x, HomeGoalkeeperPos.y, 0f);
            PlayerAgent gk = SpawnMember(
                $"{team}_GK",
                team,
                true,
                0,
                TacticalRole.Goalkeeper,
                gkPos,
                facingRot,
                goalkeeperMaterial,
                true
            );

            if (isHome) _homeGoalkeeper = gk;
            else _awayGoalkeeper = gk;

            // 2. Seis jogadores de linha
            List<PlayerAgent> outfieldList = isHome ? _homeOutfield : _awayOutfield;

            for (int i = 0; i < OutfieldBlueprints.Length; i++)
            {
                FormationBlueprint bp = OutfieldBlueprints[i];
                int slotOrder = i + 1;

                // Espelha X e Z para o time Away manter confrontos diretos equilibrados
                Vector3 pos = isHome
                    ? bp.HomePosition
                    : new Vector3(-bp.HomePosition.x, bp.HomePosition.y, -bp.HomePosition.z);

                bool startsActive = slotOrder <= startingOutfieldPerTeam;

                PlayerAgent agent = SpawnMember(
                    $"{team}_{slotOrder}_{bp.Label}",
                    team,
                    false,
                    slotOrder,
                    bp.Role,
                    pos,
                    facingRot,
                    outfieldMaterial,
                    startsActive
                );

                outfieldList.Add(agent);
            }
        }

        private PlayerAgent SpawnMember(
            string objectName,
            TeamSide team,
            bool isGoalkeeper,
            int slotOrder,
            TacticalRole role,
            Vector3 position,
            Quaternion rotation,
            Material bodyMaterial,
            bool startsActive)
        {
            GameObject go = Instantiate(playerPrefab, position, rotation, _teamsRoot);
            go.name = objectName;

            PlayerAgent agent = go.GetComponent<PlayerAgent>();
            if (agent != null)
            {
                agent.ConfigureIdentity(team, isGoalkeeper, slotOrder, bodyMaterial);

                // Apenas o Slot 1 do Home inicia no controle humano; demais começam em IA
                ControlMode initialMode = (team == TeamSide.Home && !isGoalkeeper && slotOrder == 1)
                    ? ControlMode.Human
                    : ControlMode.AI;
                agent.SetControlMode(initialMode);

                _spawnSlots[agent] = new SpawnSlot
                {
                    Position = position,
                    Rotation = rotation,
                    Role = role,
                    IsGoalkeeper = isGoalkeeper,
                    SlotOrder = slotOrder
                };
            }

            if (!isGoalkeeper && go.TryGetComponent(out SimpleAIController ai))
            {
                ai.ConfigureTacticalSlot(position, role);
            }

            go.SetActive(startsActive);
            return agent;
        }

        private void ResetSingleAgent(PlayerAgent agent, SpawnSlot slot)
        {
            if (agent.TryGetComponent(out PlayerSkillMoves skills))
            {
                skills.CancelActiveSkill();
            }

            if (agent.TryGetComponent(out PlayerTackle tackle))
            {
                tackle.CancelTackle();
            }

            if (agent.TryGetComponent(out PlayerMovement movement))
            {
                movement.ResetPosition(slot.Position, slot.Rotation);
            }

            if (!slot.IsGoalkeeper && agent.TryGetComponent(out SimpleAIController ai))
            {
                ai.TriggerKickoffDelay();
            }
        }

        private void ClearExistingTeams()
        {
            _homeOutfield.Clear();
            _awayOutfield.Clear();
            _spawnSlots.Clear();
            _homeGoalkeeper = null;
            _awayGoalkeeper = null;

            if (_teamsRoot != null)
            {
                Destroy(_teamsRoot.gameObject);
                _teamsRoot = null;
            }
        }
    }
}