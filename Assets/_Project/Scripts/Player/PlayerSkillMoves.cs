using System;
using System.Collections;
using UnityEngine;
using Showtime7.Input;

namespace Showtime7.Player
{
    public enum SkillMoveType
    {
        None,
        SharpCutLeft,
        SharpCutRight,
        Elastico,
        Panna,
        Flick
    }

    [RequireComponent(typeof(PlayerMovement), typeof(PlayerBallControl))]
    public class PlayerSkillMoves : MonoBehaviour
    {
        // Evento pronto para alimentar Trunfo Gol de Placa (3s), Modo Flow e Gaiola X1
        public event Action<SkillMoveType, Vector3> OnSkillMoveExecuted;

        [Header("Geral")]
        [SerializeField] private float globalCooldown = 0.45f;
        [SerializeField] private float stickTriggerThreshold = 0.6f;
        [SerializeField] private float stickResetThreshold = 0.25f;

        [Header("1. Corte Seco (Sharp Cut)")]
        [SerializeField] private float cutBurstSpeed = 11.5f;
        [SerializeField] private float cutDuration = 0.22f;
        [SerializeField] private float cutBallSideOffset = 0.65f;

        [Header("2. Elástico")]
        [SerializeField] private float elasticoFeintDuration = 0.14f;
        [SerializeField] private float elasticoSnapDuration = 0.22f;
        [SerializeField] private float elasticoFeintOffset = 0.95f;
        [SerializeField] private float elasticoSnapOffset = 0.75f;
        [SerializeField] private float elasticoFeintSpeed = 4.5f;
        [SerializeField] private float elasticoExitSpeed = 11.5f;

        [Header("3. Caneta (Panna)")]
        [SerializeField] private float pannaBallForce = 5.8f;
        [SerializeField] private float pannaBallLift = 0.02f;
        [SerializeField] private float pannaPickupCooldown = 0.28f;
        [SerializeField] private float pannaChaseSpeed = 10.8f;
        [SerializeField] private float pannaBurstDuration = 0.26f;

        [Header("4. Chapéu (Flick)")]
        [SerializeField] private float flickBallForce = 4.0f;
        [SerializeField] private float flickForwardRatio = 0.52f;
        [SerializeField] private float flickUpRatio = 0.85f;
        [SerializeField] private float flickPickupCooldown = 0.35f;
        [SerializeField] private float flickFollowSpeed = 8.5f;
        [SerializeField] private float flickBurstDuration = 0.24f;

        private PlayerMovement _movement;
        private PlayerBallControl _ballControl;
        private Showtime7InputActions _input;

        private Coroutine _activeSkillRoutine;
        private float _cooldownTimer;
        private bool _skillStickArmed = true;

        public bool IsPerformingSkill => _activeSkillRoutine != null;

        private void Awake()
        {
            _movement = GetComponent<PlayerMovement>();
            _ballControl = GetComponent<PlayerBallControl>();
            _input = new Showtime7InputActions();
        }

        private void OnEnable()
        {
            _input.Gameplay.Enable();
        }

        private void OnDisable()
        {
            CancelActiveSkill();
            _input.Gameplay.Disable();
        }

        private void OnDestroy()
        {
            _input.Dispose();
        }

        private void Update()
        {
            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= Time.deltaTime;
            }

            Vector2 stickInput = _input.Gameplay.SkillStick.ReadValue<Vector2>();
            if (stickInput.magnitude < stickResetThreshold)
            {
                _skillStickArmed = true;
            }

            if (IsPerformingSkill || _cooldownTimer > 0f || !_ballControl.HasBall) return;

            if (_input.Gameplay.SkillSpecial.WasPressedThisFrame())
            {
                StartSkill(SkillMoveType.Elastico);
                return;
            }

            if (_skillStickArmed && stickInput.magnitude >= stickTriggerThreshold)
            {
                _skillStickArmed = false;
                SkillMoveType chosenMove = ResolveRelativeSkill(stickInput);
                if (chosenMove != SkillMoveType.None)
                {
                    StartSkill(chosenMove);
                }
            }
        }

        public void CancelActiveSkill()
        {
            if (_activeSkillRoutine != null)
            {
                StopCoroutine(_activeSkillRoutine);
                _activeSkillRoutine = null;
            }

            _movement.ClearVelocityOverride();
            _ballControl.ClearSkillDribbleOffset();
        }

        private SkillMoveType ResolveRelativeSkill(Vector2 stickInput)
        {
            // Converte o toque das setas/analógico direito para a referência do corpo do jogador
            Vector3 worldStickDir = new Vector3(stickInput.x, 0f, stickInput.y).normalized;
            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            float forwardDot = Vector3.Dot(worldStickDir, forward);
            float rightDot = Vector3.Dot(worldStickDir, right);

            if (Mathf.Abs(forwardDot) >= Mathf.Abs(rightDot))
            {
                return forwardDot >= 0f ? SkillMoveType.Panna : SkillMoveType.Flick;
            }

            return rightDot >= 0f ? SkillMoveType.SharpCutRight : SkillMoveType.SharpCutLeft;
        }

        private void StartSkill(SkillMoveType moveType)
        {
            _cooldownTimer = globalCooldown;
            OnSkillMoveExecuted?.Invoke(moveType, transform.position);

            switch (moveType)
            {
                case SkillMoveType.SharpCutLeft:
                    _activeSkillRoutine = StartCoroutine(SharpCutRoutine(-1f));
                    break;
                case SkillMoveType.SharpCutRight:
                    _activeSkillRoutine = StartCoroutine(SharpCutRoutine(1f));
                    break;
                case SkillMoveType.Elastico:
                    _activeSkillRoutine = StartCoroutine(ElasticoRoutine());
                    break;
                case SkillMoveType.Panna:
                    _activeSkillRoutine = StartCoroutine(PannaRoutine());
                    break;
                case SkillMoveType.Flick:
                    _activeSkillRoutine = StartCoroutine(FlickRoutine());
                    break;
            }
        }

        private IEnumerator SharpCutRoutine(float sideSign)
        {
            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 cutDir = (right * sideSign + forward * 0.25f).normalized;

            _ballControl.SetSkillDribbleOffset(new Vector3(cutBallSideOffset * sideSign, 0f, 0.2f));
            _movement.SetVelocityOverride(cutDir * cutBurstSpeed, cutDuration);

            float elapsed = 0f;
            while (elapsed < cutDuration)
            {
                // Permite cancelar o drible instantaneamente se o jogador chutar ou passar
                if (!_ballControl.HasBall) break;

                elapsed += Time.deltaTime;
                yield return null;
            }

            FinishSkill();
        }

        private IEnumerator ElasticoRoutine()
        {
            Vector3 forward = GetFlatForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            // Se o jogador estiver inclinando o direcional para um lado, sai para esse lado; senão, sai para a direita
            float exitSign = 1f;
            if (_movement.IsMoving)
            {
                float moveSide = Vector3.Dot(_movement.MoveDirection, right);
                if (Mathf.Abs(moveSide) > 0.2f)
                {
                    exitSign = Mathf.Sign(moveSide);
                }
            }

            float feintSign = -exitSign;

            // Fase 1: ameaça rápida para fora (chicoteia a bola para o lado da finta)
            Vector3 feintDir = (forward * 0.7f + right * feintSign * 0.7f).normalized;
            _ballControl.SetSkillDribbleOffset(new Vector3(elasticoFeintOffset * feintSign, 0f, 0.25f));
            _movement.SetVelocityOverride(feintDir * elasticoFeintSpeed, elasticoFeintDuration);

            float elapsed = 0f;
            while (elapsed < elasticoFeintDuration)
            {
                if (!_ballControl.HasBall)
                {
                    FinishSkill();
                    yield break;
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            // Fase 2: puxada seca para o lado oposto com arranque diagonal
            Vector3 exitDir = (forward * 0.85f + right * exitSign * 0.55f).normalized;
            _ballControl.SetSkillDribbleOffset(new Vector3(elasticoSnapOffset * exitSign, 0f, 0.35f));
            _movement.SetVelocityOverride(exitDir * elasticoExitSpeed, elasticoSnapDuration);

            elapsed = 0f;
            while (elapsed < elasticoSnapDuration)
            {
                if (!_ballControl.HasBall) break;

                elapsed += Time.deltaTime;
                yield return null;
            }

            FinishSkill();
        }

        private IEnumerator PannaRoutine()
        {
            Vector3 forward = GetFlatForward();
            Vector3 launchDir = (forward + Vector3.up * pannaBallLift).normalized;

            // Impulso calculado para a massa 0.45kg da bola (~12.9 m/s) para o jogador alcançar na corrida
            _ballControl.LaunchBallFromSkill(launchDir, pannaBallForce, pannaPickupCooldown);
            _movement.SetVelocityOverride(forward * pannaChaseSpeed, pannaBurstDuration);

            yield return new WaitForSeconds(pannaBurstDuration);
            FinishSkill();
        }

        private IEnumerator FlickRoutine()
        {
            Vector3 forward = GetFlatForward();
            Vector3 launchDir = (forward * flickForwardRatio + Vector3.up * flickUpRatio).normalized;

            // Arco calibrado para passar ~2.9m de altura (acima de uma cápsula de 1.8m) e cair na passada
            _ballControl.LaunchBallFromSkill(launchDir, flickBallForce, flickPickupCooldown);
            _movement.SetVelocityOverride(forward * flickFollowSpeed, flickBurstDuration);

            yield return new WaitForSeconds(flickBurstDuration);
            FinishSkill();
        }

        private void FinishSkill()
        {
            _movement.ClearVelocityOverride();
            _ballControl.ClearSkillDribbleOffset();
            _activeSkillRoutine = null;
        }

        private Vector3 GetFlatForward()
        {
            Vector3 dir = _movement.IsMoving ? _movement.MoveDirection : transform.forward;
            dir.y = 0f;
            return dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.right;
        }
    }
}