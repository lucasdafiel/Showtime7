using System.Collections;
using UnityEngine;
using TMPro;
using Showtime7.Ball;
using Showtime7.Player;

namespace Showtime7.Core
{
    public class SandboxScoreManager : MonoBehaviour
    {
        [Header("Sensores de Gol")]
        [SerializeField] private GoalZone westGoalZone;
        [SerializeField] private GoalZone eastGoalZone;

        [Header("Referências para Reset")]
        [SerializeField] private BallController ball;
        [SerializeField] private PlayerMovement player;
        [SerializeField] private Vector3 ballKickoffPosition = new Vector3(0f, 1.2f, 0f);
        [SerializeField] private Vector3 playerKickoffPosition = new Vector3(-4f, 1f, 0f);
        [SerializeField] private float resetDelaySeconds = 1.5f;

        [Header("HUD Temporária")]
        [SerializeField] private TMP_Text scoreText;
        [SerializeField] private TMP_Text goalBannerText;

        private int _homeScore;
        private int _awayScore;
        private bool _isResetting;

        private void Start()
        {
            UpdateScoreUI();
            SetGoalBanner(false, string.Empty);
        }

        private void OnEnable()
        {
            if (westGoalZone != null) westGoalZone.OnGoalScored += HandleGoalScored;
            if (eastGoalZone != null) eastGoalZone.OnGoalScored += HandleGoalScored;
        }

        private void OnDisable()
        {
            if (westGoalZone != null) westGoalZone.OnGoalScored -= HandleGoalScored;
            if (eastGoalZone != null) eastGoalZone.OnGoalScored -= HandleGoalScored;
        }

        private void HandleGoalScored(TeamSide scoringTeam, BallController scoredBall)
        {
            // Trava contra contagem dupla caso a bola quique na rede e cruze o sensor novamente antes do reset
            if (_isResetting || scoringTeam == TeamSide.None) return;

            if (scoringTeam == TeamSide.Home)
            {
                _homeScore++;
            }
            else
            {
                _awayScore++;
            }

            UpdateScoreUI();
            string label = scoringTeam == TeamSide.Home ? "GOL! HOME" : "GOL! AWAY";
            SetGoalBanner(true, label);

            StartCoroutine(ResetAfterGoalRoutine());
        }

        private IEnumerator ResetAfterGoalRoutine()
        {
            _isResetting = true;
            yield return new WaitForSeconds(resetDelaySeconds);

            if (ball != null)
            {
                ball.ResetBall(ballKickoffPosition);
            }

            if (player != null)
            {
                player.ResetPosition(playerKickoffPosition, Quaternion.LookRotation(Vector3.right));
            }

            SetGoalBanner(false, string.Empty);
            _isResetting = false;
        }

        private void UpdateScoreUI()
        {
            if (scoreText == null) return;
            scoreText.text = $"HOME  {_homeScore} - {_awayScore}  AWAY";
        }

        private void SetGoalBanner(bool visible, string message)
        {
            if (goalBannerText == null) return;
            goalBannerText.gameObject.SetActive(visible);
            goalBannerText.text = message;
        }
    }
}