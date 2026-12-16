using UnityEngine;

namespace Showtime7.Core
{
    public class ArenaCameraController : MonoBehaviour
    {
        [Header("Alvos")]
        [SerializeField] private Transform playerTarget;
        [SerializeField] private Transform ballTarget;
        [Range(0f, 1f)]
        [SerializeField] private float ballFocusWeight = 0.55f;

        [Header("Enquadramento da Arena")]
        [SerializeField] private Vector3 baseOffset = new Vector3(0f, 14f, -15f);
        [SerializeField] private float cameraPitch = 42f;
        [SerializeField] private float smoothTime = 0.18f;

        [Header("Zoom Dinâmico")]
        [SerializeField] private float distanceZoomFactor = 0.25f;
        [SerializeField] private float maxExtraZoom = 6f;

        [Header("Limites do Foco (Quadra 36x20)")]
        [SerializeField] private Vector2 focusBoundsX = new Vector2(-10f, 10f);
        [SerializeField] private Vector2 focusBoundsZ = new Vector2(-4f, 4f);

        private Vector3 _smoothVelocity;

        private void LateUpdate()
        {
            if (playerTarget == null && ballTarget == null) return;

            Vector3 focusPoint = CalculateFocusPoint();
            focusPoint.x = Mathf.Clamp(focusPoint.x, focusBoundsX.x, focusBoundsX.y);
            focusPoint.y = Mathf.Clamp(focusPoint.y, 0f, 2f);
            focusPoint.z = Mathf.Clamp(focusPoint.z, focusBoundsZ.x, focusBoundsZ.y);

            float extraZoom = CalculateExtraZoom();
            // Afasta a câmera mantendo o mesmo ângulo da lente quando jogador e bola se separam
            Vector3 zoomOffset = baseOffset.normalized * extraZoom;
            Vector3 desiredPosition = focusPoint + baseOffset + zoomOffset;

            transform.position = Vector3.SmoothDamp(
                transform.position,
                desiredPosition,
                ref _smoothVelocity,
                smoothTime
            );

            transform.rotation = Quaternion.Euler(cameraPitch, 0f, 0f);
        }

        public void SetPlayerTarget(Transform newTarget)
        {
            playerTarget = newTarget;
        }

        private Vector3 CalculateFocusPoint()
        {
            if (playerTarget != null && ballTarget != null)
            {
                return Vector3.Lerp(playerTarget.position, ballTarget.position, ballFocusWeight);
            }

            return ballTarget != null ? ballTarget.position : playerTarget.position;
        }

        private float CalculateExtraZoom()
        {
            if (playerTarget == null || ballTarget == null) return 0f;

            float separation = Vector3.Distance(playerTarget.position, ballTarget.position);
            return Mathf.Clamp(separation * distanceZoomFactor, 0f, maxExtraZoom);
        }
    }
}