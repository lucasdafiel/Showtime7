using System;
using UnityEngine;
using Unity.Scripting.LifecycleManagement;

namespace Showtime7.Player
{
    /// <summary>
    /// Ponte entre a física arcade do jogador (Rigidbody) e o corpo humanoide (Animator + VisualRoot).
    /// Mantém a física no controle total (sem Root Motion), aplica inclinação procedural nas curvas
    /// e espelha cores de uniforme/Stun no SkinnedMeshRenderer usando MaterialPropertyBlock.
    /// </summary>
    [NoAutoStaticsCleanup]
    public class PlayerAnimatorBridge : MonoBehaviour
    {
        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");

        [Header("Referências Visuais")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Animator characterAnimator;

        [Tooltip("MeshRenderer antigo da cápsula (desmarcado). Usado como ponte automática de cor de time e Stun.")]
        [SerializeField] private Renderer legacyColorSource;

        [Header("Locomoção (Blend Tree)")]
        [Tooltip("Abaixo dessa velocidade (m/s), o boneco entra em Idle.")]
        [SerializeField] private float idleSpeedThreshold = 0.15f;

        [Tooltip("Velocidade de corrida normal (mapeada para 0.55 na Blend Tree).")]
        [SerializeField] private float runReferenceSpeed = 6.0f;

        [Tooltip("Velocidade de sprint (mapeada para 1.0 na Blend Tree).")]
        [SerializeField] private float sprintReferenceSpeed = 9.5f;

        [Tooltip("Suavização da transição Idle -> Run -> Sprint.")]
        [SerializeField] private float speedDampTime = 0.08f;

        [Header("Game Feel — Inclinação Procedural")]
        [Tooltip("Ângulo máximo de inclinação lateral ao fazer curvas correndo.")]
        [SerializeField] private float maxTurnLeanAngle = 14f;

        [Tooltip("Inclinação frontal sutil ao correr em alta velocidade.")]
        [SerializeField] private float maxForwardLeanAngle = 7f;

        [Tooltip("Taxa de giro (graus/seg) que atinge a inclinação lateral máxima.")]
        [SerializeField] private float yawRateForMaxLean = 320f;

        [Tooltip("Velocidade de resposta da inclinação do tronco.")]
        [SerializeField] private float leanSmoothSpeed = 12f;

        [Header("Uniforme (URP MaterialPropertyBlock)")]
        [SerializeField] private bool syncFromLegacyRenderer = true;

        [Tooltip("Escurece automaticamente as articulações (Alpha_Joints) para dar contraste de uniforme.")]
        [Range(0f, 0.9f)]
        [SerializeField] private float jointDarkenFactor = 0.55f;

        private Rigidbody _rb;
        private Renderer[] _characterRenderers;
        private MaterialPropertyBlock _sourceBlock;
        private MaterialPropertyBlock _targetBlock;

        private float _previousYaw;
        private float _currentRoll;
        private float _currentPitch;

        private bool _hasManualOverride;
        private Color _manualPrimaryColor = Color.white;
        private Color _manualSecondaryColor = Color.gray;
        private Color _lastAppliedColor;
        private bool _hasAppliedColor;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _sourceBlock = new MaterialPropertyBlock();
            _targetBlock = new MaterialPropertyBlock();

            if (visualRoot == null)
            {
                Transform foundVisual = transform.Find("VisualRoot");
                if (foundVisual != null)
                {
                    visualRoot = foundVisual;
                }
            }

            if (characterAnimator == null && visualRoot != null)
            {
                characterAnimator = visualRoot.GetComponentInChildren<Animator>();
            }

            // Garante que a animação nunca brigue com o Rigidbody nem quebre a blindagem das paredes.
            if (characterAnimator != null)
            {
                characterAnimator.applyRootMotion = false;
            }

            if (legacyColorSource == null)
            {
                Renderer rootRenderer = GetComponent<Renderer>();
                if (rootRenderer != null && (visualRoot == null || !rootRenderer.transform.IsChildOf(visualRoot)))
                {
                    legacyColorSource = rootRenderer;
                }
            }

            if (visualRoot != null)
            {
                _characterRenderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            }

            _previousYaw = transform.eulerAngles.y;
        }

        private void Start()
        {
            SyncUniformColors(forceUpdate: true);
        }

        private void Update()
        {
            UpdateLocomotionBlendTree();
            UpdateProceduralLean();
        }

        private void LateUpdate()
        {
            if (syncFromLegacyRenderer && !_hasManualOverride)
            {
                SyncUniformColors(forceUpdate: false);
            }
        }

        /// <summary>
        /// Permite definir cores de uniforme diretamente via código (pronto para Editor de Orgs no Marco 4).
        /// </summary>
        public void SetKitColors(Color primaryColor, Color secondaryColor)
        {
            _hasManualOverride = true;
            _manualPrimaryColor = primaryColor;
            _manualSecondaryColor = secondaryColor;
            ApplyColorsToCharacter(_manualPrimaryColor, _manualSecondaryColor);
        }

        public void ClearManualKitOverride()
        {
            _hasManualOverride = false;
            SyncUniformColors(forceUpdate: true);
        }

        private void UpdateLocomotionBlendTree()
        {
            if (characterAnimator == null || _rb == null)
            {
                return;
            }

            Vector3 vel = _rb.linearVelocity;
            Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);
            float speed = horizontalVel.magnitude;

            float normalizedSpeed;
            if (speed <= idleSpeedThreshold)
            {
                normalizedSpeed = 0f;
            }
            else if (speed <= runReferenceSpeed)
            {
                // Mapeia 0 -> runReferenceSpeed para 0.0 -> 0.55 (estado Run na Blend Tree).
                normalizedSpeed = Mathf.Lerp(0f, 0.55f, speed / Mathf.Max(0.1f, runReferenceSpeed));
            }
            else
            {
                // Mapeia runReferenceSpeed -> sprintReferenceSpeed para 0.55 -> 1.0 (estado Sprint).
                float sprintT = Mathf.InverseLerp(runReferenceSpeed, Mathf.Max(runReferenceSpeed + 0.1f, sprintReferenceSpeed), speed);
                normalizedSpeed = Mathf.Lerp(0.55f, 1.0f, sprintT);
            }

            characterAnimator.SetFloat(SpeedHash, normalizedSpeed, speedDampTime, Time.deltaTime);
        }

        private void UpdateProceduralLean()
        {
            if (visualRoot == null || _rb == null || Time.deltaTime <= 0.0001f)
            {
                return;
            }

            Vector3 vel = _rb.linearVelocity;
            Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);
            float speed = horizontalVel.magnitude;
            float speedFactor = Mathf.Clamp01(speed / Mathf.Max(0.1f, runReferenceSpeed));

            // Calcula a taxa de giro no eixo Y ignorando saltos instantâneos (ex.: reset pós-gol).
            float currentYaw = transform.eulerAngles.y;
            float deltaYaw = Mathf.DeltaAngle(_previousYaw, currentYaw);
            _previousYaw = currentYaw;

            float yawRate = Mathf.Abs(deltaYaw) > 90f ? 0f : deltaYaw / Time.deltaTime;
            float normalizedTurn = Mathf.Clamp(yawRate / Mathf.Max(1f, yawRateForMaxLean), -1f, 1f);

            // Na Unity, rotação Z negativa inclina o tronco para a direita (+X), acompanhando curvas para a direita.
            float targetRoll = -normalizedTurn * maxTurnLeanAngle * speedFactor;

            // Inclina para frente apenas ao avançar frontalmente (evita inclinação estranha quando o goleiro recua ou desloca de lado).
            Vector3 localVel = transform.InverseTransformDirection(horizontalVel);
            float forwardFactor = Mathf.Clamp01(Mathf.Max(0f, localVel.z) / Mathf.Max(0.1f, sprintReferenceSpeed));
            float targetPitch = forwardFactor * maxForwardLeanAngle;

            float lerpT = 1f - Mathf.Exp(-leanSmoothSpeed * Time.deltaTime);
            _currentRoll = Mathf.Lerp(_currentRoll, targetRoll, lerpT);
            _currentPitch = Mathf.Lerp(_currentPitch, targetPitch, lerpT);

            visualRoot.localRotation = Quaternion.Euler(_currentPitch, 0f, _currentRoll);
        }

        private void SyncUniformColors(bool forceUpdate)
        {
            if (legacyColorSource == null || _characterRenderers == null || _characterRenderers.Length == 0)
            {
                return;
            }

            Color resolvedColor = ResolveSourceColor();
            if (!forceUpdate && _hasAppliedColor && ApproximatelySameColor(resolvedColor, _lastAppliedColor))
            {
                return;
            }

            _lastAppliedColor = resolvedColor;
            _hasAppliedColor = true;

            Color secondaryColor = Color.Lerp(resolvedColor, Color.black, jointDarkenFactor);
            ApplyColorsToCharacter(resolvedColor, secondaryColor);
        }

        private Color ResolveSourceColor()
        {
            legacyColorSource.GetPropertyBlock(_sourceBlock);

            // Prioriza MaterialPropertyBlock (captura automaticamente o flash de Stun do PlayerAgent).
            Color blockBase = _sourceBlock.GetColor(BaseColorId);
            if (blockBase.a > 0.01f)
            {
                return blockBase;
            }

            Color blockLegacy = _sourceBlock.GetColor(LegacyColorId);
            if (blockLegacy.a > 0.01f)
            {
                return blockLegacy;
            }

            Material mat = legacyColorSource.sharedMaterial;
            if (mat != null)
            {
                if (mat.HasProperty(BaseColorId))
                {
                    return mat.GetColor(BaseColorId);
                }

                if (mat.HasProperty(LegacyColorId))
                {
                    return mat.GetColor(LegacyColorId);
                }
            }

            return Color.white;
        }

        private void ApplyColorsToCharacter(Color primaryColor, Color secondaryColor)
        {
            if (_characterRenderers == null)
            {
                return;
            }

            for (int i = 0; i < _characterRenderers.Length; i++)
            {
                Renderer r = _characterRenderers[i];
                if (r == null)
                {
                    continue;
                }

                bool isJoint = r.name.IndexOf("Joint", StringComparison.OrdinalIgnoreCase) >= 0;
                Color finalColor = isJoint ? secondaryColor : primaryColor;

                r.GetPropertyBlock(_targetBlock);
                _targetBlock.SetColor(BaseColorId, finalColor);
                _targetBlock.SetColor(LegacyColorId, finalColor);
                r.SetPropertyBlock(_targetBlock);
            }
        }

        private static bool ApproximatelySameColor(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.005f
                && Mathf.Abs(a.g - b.g) < 0.005f
                && Mathf.Abs(a.b - b.b) < 0.005f
                && Mathf.Abs(a.a - b.a) < 0.005f;
        }
    }
}