using UnityEngine;
using UnityEngine.UI;
using Showtime7.Player;

namespace Showtime7.UI
{
    public class PlayerChargeBarUI : MonoBehaviour
    {
        [Header("Referências")]
        [SerializeField] private PlayerBallControl ballControl;
        [SerializeField] private GameObject barRoot;
        [SerializeField] private Image fillImage;

        [Header("Cores por Força")]
        [SerializeField] private Color lowPowerColor = new Color(0.2f, 0.9f, 0.3f);
        [SerializeField] private Color midPowerColor = new Color(1f, 0.85f, 0.1f);
        [SerializeField] private Color maxPowerColor = new Color(0.95f, 0.2f, 0.2f);

        private Camera _mainCamera;

        private void Awake()
        {
            _mainCamera = Camera.main;

            if (ballControl == null)
            {
                ballControl = GetComponentInParent<PlayerBallControl>();
            }

            HandleChargeChanged(0f);
        }

        private void OnEnable()
        {
            if (ballControl != null)
            {
                ballControl.OnShootChargeChanged += HandleChargeChanged;
            }
        }

        private void OnDisable()
        {
            if (ballControl != null)
            {
                ballControl.OnShootChargeChanged -= HandleChargeChanged;
            }
        }

        private void LateUpdate()
        {
            if (barRoot == null || !barRoot.activeSelf) return;

            AlignToCamera();
        }

        private void HandleChargeChanged(float normalizedCharge)
        {
            if (barRoot == null || fillImage == null) return;

            bool showBar = normalizedCharge > 0.01f;
            barRoot.SetActive(showBar);

            if (!showBar) return;

            float clamped = Mathf.Clamp01(normalizedCharge);

            // Escala apenas no eixo X (com Pivot X = 0, cresce da esquerda para a direita sem precisar de Sprite)
            fillImage.rectTransform.localScale = new Vector3(clamped, 1f, 1f);
            fillImage.color = EvaluatePowerColor(clamped);

            AlignToCamera();
        }

        private void AlignToCamera()
        {
            if (_mainCamera == null)
            {
                _mainCamera = Camera.main;
                if (_mainCamera == null) return;
            }

            // Copia a rotação exata da câmera para o plano 2D ficar sempre reto na tela, ignorando o giro do jogador
            transform.rotation = _mainCamera.transform.rotation;
        }

        private Color EvaluatePowerColor(float t)
        {
            if (t < 0.5f)
            {
                return Color.Lerp(lowPowerColor, midPowerColor, t * 2f);
            }

            return Color.Lerp(midPowerColor, maxPowerColor, (t - 0.5f) * 2f);
        }
    }
}