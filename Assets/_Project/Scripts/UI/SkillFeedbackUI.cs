using System.Collections;
using UnityEngine;
using TMPro;
using Showtime7.Player;

namespace Showtime7.UI
{
    public class SkillFeedbackUI : MonoBehaviour
    {
        [SerializeField] private PlayerSkillMoves playerSkills;
        [SerializeField] private TMP_Text feedbackText;
        [SerializeField] private float displayDuration = 0.85f;

        private Coroutine _hideRoutine;

        private void Awake()
        {
            if (feedbackText != null)
            {
                feedbackText.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (playerSkills != null)
            {
                playerSkills.OnSkillMoveExecuted += HandleSkillExecuted;
            }
        }

        private void OnDisable()
        {
            if (playerSkills != null)
            {
                playerSkills.OnSkillMoveExecuted -= HandleSkillExecuted;
            }
        }

        public void SetPlayerSkills(PlayerSkillMoves newSkills)
        {
            if (playerSkills == newSkills) return;

            if (isActiveAndEnabled && playerSkills != null)
            {
                playerSkills.OnSkillMoveExecuted -= HandleSkillExecuted;
            }

            playerSkills = newSkills;

            if (isActiveAndEnabled && playerSkills != null)
            {
                playerSkills.OnSkillMoveExecuted += HandleSkillExecuted;
            }
        }

        private void HandleSkillExecuted(SkillMoveType moveType, Vector3 worldPos)
        {
            if (feedbackText == null) return;

            feedbackText.text = moveType switch
            {
                SkillMoveType.SharpCutLeft => "CORTE SECO!",
                SkillMoveType.SharpCutRight => "CORTE SECO!",
                SkillMoveType.Elastico => "ELÁSTICO!",
                SkillMoveType.Panna => "CANETA!",
                SkillMoveType.Flick => "CHAPÉU!",
                _ => string.Empty
            };

            feedbackText.gameObject.SetActive(true);

            if (_hideRoutine != null)
            {
                StopCoroutine(_hideRoutine);
            }

            _hideRoutine = StartCoroutine(HideAfterDelay());
        }

        private IEnumerator HideAfterDelay()
        {
            yield return new WaitForSeconds(displayDuration);
            if (feedbackText != null)
            {
                feedbackText.gameObject.SetActive(false);
            }
            _hideRoutine = null;
        }
    }
}