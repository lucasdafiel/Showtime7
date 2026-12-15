using System;
using UnityEngine;
using Showtime7.Ball;

namespace Showtime7.Core
{
    public enum TeamSide
    {
        None,
        Home,
        Away
    }

    [RequireComponent(typeof(Collider))]
    public class GoalZone : MonoBehaviour
    {
        // Evento desacoplado que no Marco 2 alimentará o MatchStateMachine e os multiplicadores (Bola Dourada / Iluminado / Gol de Placa)
        public event Action<TeamSide, BallController> OnGoalScored;

        [Header("Configuração do Gol")]
        [Tooltip("Time que recebe o ponto quando a bola entra nesta baliza.")]
        [SerializeField] private TeamSide scoringTeam = TeamSide.Home;
        [SerializeField] private float netVelocityRetention = 0.25f;

        private void Awake()
        {
            // Garante que o sensor nunca bloqueie fisicamente a entrada da bola
            Collider col = GetComponent<Collider>();
            col.isTrigger = true;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out BallController ball)) return;

            // Se o jogador entrou com bola e tudo no gol, solta a posse e amortece a bola na rede
            ball.ReleasePossession();
            ball.DampenVelocity(netVelocityRetention);

            OnGoalScored?.Invoke(scoringTeam, ball);
        }
    }
}