using UnityEngine;
using Showtime7.Core;
using Showtime7.Input;

namespace Showtime7.Player
{
    public enum ControlMode
    {
        Human,
        AI
    }

    // Executa antes dos scripts de movimento, posse e drible para garantir inputs sincronizados no mesmo frame
    [DefaultExecutionOrder(-50)]
    public class PlayerAgent : MonoBehaviour
    {
        private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");

        [Header("Identidade")]
        [SerializeField] private TeamSide team = TeamSide.Home;
        [SerializeField] private ControlMode controlMode = ControlMode.Human;

        [Header("Feedback Visual de Desequilíbrio (Stun)")]
        [SerializeField] private Renderer bodyRenderer;
        [SerializeField] private Color stunnedTint = new Color(1f, 0.85f, 0.2f, 1f);

        private Showtime7InputActions _input;
        private MaterialPropertyBlock _propBlock;
        private float _stunTimer;
        private bool _wasStunned;

        public TeamSide Team => team;
        public ControlMode CurrentControlMode => controlMode;
        public bool IsHumanControlled => controlMode == ControlMode.Human;
        public bool IsStunned => _stunTimer > 0f;

        // Comandos do frame atual consumidos por Movement, BallControl, SkillMoves e Tackle
        public Vector2 MoveInput { get; private set; }
        public bool SprintHeld { get; private set; }
        public bool PassPressed { get; private set; }
        public bool ShootHeld { get; private set; }
        public bool TacklePressed { get; private set; }
        public Vector2 SkillStickInput { get; private set; }
        public bool SkillSpecialPressed { get; private set; }

        private void Awake()
        {
            if (bodyRenderer == null)
            {
                bodyRenderer = GetComponent<Renderer>();
            }

            _propBlock = new MaterialPropertyBlock();

            if (IsHumanControlled)
            {
                EnsureInputInitialized();
            }
        }

        private void OnEnable()
        {
            if (IsHumanControlled)
            {
                EnsureInputInitialized();
                _input.Gameplay.Enable();
            }
        }

        private void OnDisable()
        {
            _input?.Gameplay.Disable();
            ClearAllCommands();
            ClearStunVisual();
        }

        private void OnDestroy()
        {
            _input?.Dispose();
        }

        private void Update()
        {
            if (_stunTimer > 0f)
            {
                _stunTimer -= Time.deltaTime;
                if (_stunTimer <= 0f)
                {
                    _stunTimer = 0f;
                    ClearStunVisual();
                }
            }

            if (IsStunned)
            {
                ClearAllCommands();
                return;
            }

            if (IsHumanControlled)
            {
                ReadHumanInput();
            }
        }

        private void LateUpdate()
        {
            // Reseta botões de disparo único ao fim do frame (importante para comandos vindos da IA)
            PassPressed = false;
            TacklePressed = false;
            SkillSpecialPressed = false;
        }

        public void SetTeam(TeamSide newTeam)
        {
            team = newTeam;
        }

        public void SetControlMode(ControlMode newMode)
        {
            if (controlMode == newMode) return;

            controlMode = newMode;
            ClearAllCommands();

            if (IsHumanControlled)
            {
                EnsureInputInitialized();
                if (isActiveAndEnabled)
                {
                    _input.Gameplay.Enable();
                }
            }
            else
            {
                _input?.Gameplay.Disable();
            }
        }

        public void ApplyStun(float duration)
        {
            if (duration <= 0f) return;

            _stunTimer = Mathf.Max(_stunTimer, duration);
            ClearAllCommands();
            ApplyStunVisual();
        }

        public void ClearStun()
        {
            _stunTimer = 0f;
            ClearStunVisual();
        }

        public void SetAICommands(Vector2 moveInput, bool sprintHeld, bool shootHeld)
        {
            if (IsHumanControlled || IsStunned) return;

            MoveInput = Vector2.ClampMagnitude(moveInput, 1f);
            SprintHeld = sprintHeld;
            ShootHeld = shootHeld;
            SkillStickInput = Vector2.zero;
        }

        public void TriggerAIPass()
        {
            if (IsHumanControlled || IsStunned) return;
            PassPressed = true;
        }

        public void TriggerAITackle()
        {
            if (IsHumanControlled || IsStunned) return;
            TacklePressed = true;
        }

        public void TriggerAISkillSpecial()
        {
            if (IsHumanControlled || IsStunned) return;
            SkillSpecialPressed = true;
        }

        private void ReadHumanInput()
        {
            EnsureInputInitialized();

            MoveInput = _input.Gameplay.Move.ReadValue<Vector2>();
            SprintHeld = _input.Gameplay.Sprint.IsPressed();
            PassPressed = _input.Gameplay.Pass.WasPressedThisFrame();
            ShootHeld = _input.Gameplay.Shoot.IsPressed();
            TacklePressed = _input.Gameplay.Tackle.WasPressedThisFrame();
            SkillStickInput = _input.Gameplay.SkillStick.ReadValue<Vector2>();
            SkillSpecialPressed = _input.Gameplay.SkillSpecial.WasPressedThisFrame();
        }

        private void EnsureInputInitialized()
        {
            _input ??= new Showtime7InputActions();
        }

        private void ClearAllCommands()
        {
            MoveInput = Vector2.zero;
            SprintHeld = false;
            PassPressed = false;
            ShootHeld = false;
            TacklePressed = false;
            SkillStickInput = Vector2.zero;
            SkillSpecialPressed = false;
        }

        private void ApplyStunVisual()
        {
            if (bodyRenderer == null || _wasStunned) return;

            // MaterialPropertyBlock troca a cor em URP sem instanciar cópias de material na memória
            bodyRenderer.GetPropertyBlock(_propBlock);
            _propBlock.SetColor(BaseColorPropId, stunnedTint);
            bodyRenderer.SetPropertyBlock(_propBlock);
            _wasStunned = true;
        }

        private void ClearStunVisual()
        {
            if (bodyRenderer == null || !_wasStunned) return;

            bodyRenderer.SetPropertyBlock(null);
            _wasStunned = false;
        }
    }
}