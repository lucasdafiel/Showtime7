using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Showtime7.Core;

namespace Showtime7.Ball
{
    [RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
    public class BallController : MonoBehaviour
    {
        // Eventos desacoplados para Modo Flow, Gol de Placa, Bola Dourada, Shot Clock e SFX
        public event Action<Vector3> OnWallBounce;
        public event Action<Transform, Transform> OnPossessionChanged;
        public event Action<TeamSide, TeamSide> OnTeamPossessionChanged;
        public event Action<Transform, Vector3> OnPlayerBodyDeflection;

        [Header("Física Arcade & Gramado Sintético")]
        [SerializeField] private float maxSpeed = 28f;
        [Tooltip("Arrasto proporcional à velocidade (mantém passes e chutes rápidos).")]
        [SerializeField] private float groundExtraDrag = 0.38f;
        [Tooltip("Atrito linear constante da grama (m/s²): faz toques curtos assentarem sem deslizar como gelo).")]
        [SerializeField] private float turfRollingFriction = 2.0f;
        [SerializeField] private float wallBounceBoost = 1.0f;
        [SerializeField] private float maxBounceVerticalSpeed = 4f;

        [Header("Posse Livre (Toques Físicos)")]
        [Tooltip("Distância máxima (m) que a bola pode adiantar no sprint antes de perder posse soft.")]
        [SerializeField] private float maxSoftPossessionDistance = 2.75f;
        [Tooltip("Altura máxima (m) da bola para manter posse soft.")]
        [SerializeField] private float maxSoftPossessionHeight = 1.55f;
        [SerializeField] private float releaseCollisionGraceTime = 0.18f;

        [Header("Controle Guiado Curto (Goleiro e Dribles de Pé Colado)")]
        [SerializeField] private float dribbleFollowSpeed = 24f;
        [SerializeField] private float maxDribblePullSpeed = 16f;
        [SerializeField] private float maxDribbleBreakDistance = 2.2f;
        [SerializeField] private float wallSafetyMargin = 0.06f;

        [Header("Deflexão Corporal (Contato com Jogadores)")]
        [SerializeField] private LayerMask playerLayer;
        [Range(0.2f, 0.9f)]
        [SerializeField] private float bodyDeflectionRestitution = 0.55f;
        [Range(0f, 1.2f)]
        [SerializeField] private float bodyVelocityTransfer = 0.70f;
        [SerializeField] private float maxBodyDeflectionSpeed = 16f;
        [SerializeField] private float maxBodyDeflectionLift = 2.6f;

        [Header("Proteção contra Parede à Queima-Roupa")]
        [SerializeField] private float pointBlankWallCheckDistance = 0.38f;
        [SerializeField] private float pointBlankBounceRetention = 0.55f;
        [SerializeField] private Vector3 safetyRespawnPosition = new Vector3(0f, 1.5f, 0f);
        [SerializeField] private float minAllowedY = -2f;

        [Header("Detecção")]
        [SerializeField] private LayerMask wallLayer;
        [SerializeField] private LayerMask groundLayer;
        [SerializeField] private float groundCheckDistance = 0.3f;

        [Header("Debug Temporário")]
        [SerializeField] private bool enableDebugKick = false;
        [SerializeField] private float debugKickForce = 18f;

        private Rigidbody _rb;
        private SphereCollider _sphereCollider;
        private bool _isGrounded;

        private Transform _dribblePoint;
        private Collider _ignoredOwnerCollider;
        private float _ignoreCollisionTimer;

        private Collider _tempIgnoredCollider;
        private float _tempIgnoreTimer;

        private float _worldRadius;
        private bool _useGuidedControl;

        public Vector3 Velocity => _rb.linearVelocity;
        public Transform CurrentOwner { get; private set; }
        public TeamSide CurrentOwnerTeam { get; private set; } = TeamSide.None;
        public TeamSide LastTouchTeam { get; private set; } = TeamSide.None;
        public bool HasOwner => CurrentOwner != null;
        public bool IsOwnerProtected { get; private set; }
        public float WorldRadius => _worldRadius;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _sphereCollider = GetComponent<SphereCollider>();
            _worldRadius = _sphereCollider.radius * transform.lossyScale.x;

            if (playerLayer.value == 0)
            {
                playerLayer = LayerMask.GetMask("Player");
            }

            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private void OnDisable()
        {
            RestoreIgnoredOwnerCollision();
            RestoreTempIgnoredCollider();
        }

        private void Update()
        {
            if (!enableDebugKick || HasOwner || Keyboard.current == null) return;

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                TestDiagonalKick();
            }
        }

        private void FixedUpdate()
        {
            UpdateReleaseCollisionGrace();
            UpdateTempIgnoredCollider();

            if (_rb.position.y < minAllowedY)
            {
                ResetToSafetyPosition();
                return;
            }

            if (HasOwner && _useGuidedControl)
            {
                UpdateGuidedDribble();
                return;
            }

            if (HasOwner)
            {
                ValidateSoftPossessionBounds();
            }

            CheckGrounded();
            ApplyGroundFriction();
            ClampMaxSpeed();
        }

        /// <summary>
        /// Estima a desaceleração no gramado para o PlayerBallControl calcular toques com distância precisa.
        /// </summary>
        public float EstimateGroundDeceleration(float referenceSpeed)
        {
            return turfRollingFriction + groundExtraDrag * Mathf.Max(0f, referenceSpeed);
        }

        public bool TryClaimPossession(Transform newOwner, Transform dribblePoint, Collider ownerCollider, TeamSide ownerTeam = TeamSide.None)
        {
            if (HasOwner && CurrentOwner == newOwner) return true;

            Transform previousOwner = CurrentOwner;
            TeamSide previousTeam = CurrentOwnerTeam;

            if (_ignoredOwnerCollider != null && _ignoredOwnerCollider != ownerCollider)
            {
                RestoreIgnoredOwnerCollision();
            }

            if (_tempIgnoredCollider != null && _tempIgnoredCollider == ownerCollider)
            {
                _tempIgnoredCollider = null;
                _tempIgnoreTimer = 0f;
            }

            CurrentOwner = newOwner;
            CurrentOwnerTeam = ownerTeam;
            if (ownerTeam != TeamSide.None)
            {
                LastTouchTeam = ownerTeam;
            }

            _dribblePoint = dribblePoint;
            _ignoredOwnerCollider = ownerCollider;
            _ignoreCollisionTimer = 0f;
            _useGuidedControl = false;
            IsOwnerProtected = false;

            if (_ignoredOwnerCollider != null)
            {
                Physics.IgnoreCollision(_sphereCollider, _ignoredOwnerCollider, true);
            }

            OnPossessionChanged?.Invoke(previousOwner, CurrentOwner);
            if (previousTeam != CurrentOwnerTeam)
            {
                OnTeamPossessionChanged?.Invoke(previousTeam, CurrentOwnerTeam);
            }

            return true;
        }

        public void ReleasePossession()
        {
            if (!HasOwner) return;

            Transform previousOwner = CurrentOwner;
            TeamSide previousTeam = CurrentOwnerTeam;

            CurrentOwner = null;
            CurrentOwnerTeam = TeamSide.None;
            _dribblePoint = null;
            _useGuidedControl = false;
            IsOwnerProtected = false;

            if (_ignoredOwnerCollider != null)
            {
                _ignoreCollisionTimer = releaseCollisionGraceTime;
            }

            OnPossessionChanged?.Invoke(previousOwner, null);
            if (previousTeam != TeamSide.None)
            {
                OnTeamPossessionChanged?.Invoke(previousTeam, TeamSide.None);
            }
        }

        public void SetGuidedControl(bool enabled)
        {
            _useGuidedControl = enabled && HasOwner;
        }

        public void SetOwnerProtected(bool isProtected)
        {
            IsOwnerProtected = isProtected && HasOwner;
        }

        /// <summary>
        /// Impede que a bola atravesse o tronco/pernas do dono durante curvas fechadas,
        /// empurrando-a suavemente para o lado externo do pé sem violar paredes estáticas.
        /// </summary>
        public void ResolveOwnerBodyClearance(Vector3 ownerPosition, Vector3 pushOutDir, float minClearance, Vector3 ownerFlatVelocity)
        {
            if (!HasOwner || _useGuidedControl) return;

            Vector3 flatDir = new Vector3(pushOutDir.x, 0f, pushOutDir.z);
            if (flatDir.sqrMagnitude < 0.001f) return;
            flatDir.Normalize();

            Vector3 ownerGroundOrigin = new Vector3(ownerPosition.x, _rb.position.y, ownerPosition.z);
            float safeDist = minClearance;

            // A blindagem de parede sempre tem prioridade sobre o afastamento corporal
            if (Physics.SphereCast(ownerGroundOrigin, _worldRadius, flatDir, out RaycastHit wallHit, minClearance, wallLayer))
            {
                safeDist = Mathf.Max(0f, wallHit.distance - wallSafetyMargin);
            }

            Vector3 ballFlatDelta = _rb.position - ownerGroundOrigin;
            ballFlatDelta.y = 0f;

            if (ballFlatDelta.magnitude < safeDist)
            {
                Vector3 targetPos = ownerGroundOrigin + flatDir * safeDist;
                _rb.position = new Vector3(targetPos.x, _rb.position.y, targetPos.z);

                // Garante que a bola não volte para dentro do corpo no frame físico seguinte
                Vector3 vel = _rb.linearVelocity;
                Vector3 flatVel = new Vector3(vel.x, 0f, vel.z);
                float ownerOutSpeed = Vector3.Dot(ownerFlatVelocity, flatDir);
                float ballOutSpeed = Vector3.Dot(flatVel, flatDir);
                float minOutSpeed = Mathf.Max(0.8f, ownerOutSpeed + 0.5f);

                if (ballOutSpeed < minOutSpeed)
                {
                    flatVel += flatDir * (minOutSpeed - ballOutSpeed);
                    _rb.linearVelocity = new Vector3(flatVel.x, vel.y, flatVel.z);
                    ClampMaxSpeed();
                }
            }
        }

        public void ApplyDribbleTouch(Vector3 desiredHorizontalVelocity, float verticalPop = 0f, float incomingMomentumBlend = 0.14f)
        {
            Vector3 desiredFlat = new Vector3(desiredHorizontalVelocity.x, 0f, desiredHorizontalVelocity.z);
            float desiredSpeed = desiredFlat.magnitude;

            if (desiredSpeed > 0.05f)
            {
                Vector3 touchDir = desiredFlat / desiredSpeed;
                if (Physics.SphereCast(_rb.position, _worldRadius, touchDir, out RaycastHit wallHit, pointBlankWallCheckDistance, wallLayer) &&
                    Vector3.Dot(touchDir, wallHit.normal) < 0f)
                {
                    touchDir = Vector3.Reflect(touchDir, wallHit.normal);
                    touchDir.y = 0f;
                    if (touchDir.sqrMagnitude > 0.001f)
                    {
                        touchDir.Normalize();
                    }

                    desiredFlat = touchDir * (desiredSpeed * pointBlankBounceRetention);
                    OnWallBounce?.Invoke(wallHit.point);
                }
            }

            Vector3 currentVel = _rb.linearVelocity;
            Vector3 currentFlat = new Vector3(currentVel.x, 0f, currentVel.z);

            float blend = Mathf.Clamp01(incomingMomentumBlend);
            Vector3 finalFlat = Vector3.Lerp(desiredFlat, currentFlat, blend);

            float finalY = currentVel.y;
            if (_isGrounded && verticalPop > 0f)
            {
                finalY = Mathf.Max(finalY, verticalPop);
            }

            _rb.linearVelocity = new Vector3(finalFlat.x, finalY, finalFlat.z);
            ClampMaxSpeed();

            if (CurrentOwnerTeam != TeamSide.None)
            {
                LastTouchTeam = CurrentOwnerTeam;
            }
        }

        public void TrapBall(float horizontalRetention = 0.15f)
        {
            Vector3 vel = _rb.linearVelocity;
            float r = Mathf.Clamp01(horizontalRetention);
            _rb.linearVelocity = new Vector3(vel.x * r, Mathf.Min(vel.y, 0.2f), vel.z * r);
        }

        public void TemporarilyIgnoreCollider(Collider targetCollider, float duration)
        {
            if (targetCollider == null || duration <= 0f || targetCollider == _ignoredOwnerCollider) return;

            RestoreTempIgnoredCollider();

            _tempIgnoredCollider = targetCollider;
            _tempIgnoreTimer = duration;
            Physics.IgnoreCollision(_sphereCollider, _tempIgnoredCollider, true);
        }

        public void ReleaseAndKick(Vector3 direction, float force)
        {
            TeamSide kickingTeam = CurrentOwnerTeam;
            ReleasePossession();

            if (kickingTeam != TeamSide.None)
            {
                LastTouchTeam = kickingTeam;
            }

            if (direction.sqrMagnitude < 0.001f) return;

            Vector3 kickDir = direction.normalized;
            float finalForce = force;

            if (Physics.SphereCast(_rb.position, _worldRadius, kickDir, out RaycastHit wallHit, pointBlankWallCheckDistance, wallLayer) &&
                Vector3.Dot(kickDir, wallHit.normal) < 0f)
            {
                kickDir = Vector3.Reflect(kickDir, wallHit.normal).normalized;
                finalForce *= pointBlankBounceRetention;
                OnWallBounce?.Invoke(wallHit.point);
            }

            _rb.linearVelocity = Vector3.zero;
            Kick(kickDir, finalForce);
        }

        public void Kick(Vector3 direction, float force)
        {
            if (direction.sqrMagnitude < 0.001f) return;

            _rb.AddForce(direction.normalized * force, ForceMode.Impulse);
            ClampMaxSpeed();
        }

        public void DampenVelocity(float retentionFactor)
        {
            _rb.linearVelocity *= Mathf.Clamp01(retentionFactor);
            _rb.angularVelocity *= Mathf.Clamp01(retentionFactor);
        }

        public void ResetBall(Vector3 targetPosition)
        {
            ReleasePossession();
            LastTouchTeam = TeamSide.None;
            RestoreIgnoredOwnerCollision();
            RestoreTempIgnoredCollider();
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.position = targetPosition;
            transform.position = targetPosition;
        }

        [ContextMenu("Testar Chute Diagonal")]
        public void TestDiagonalKick()
        {
            Vector3 randomDir = new Vector3(
                UnityEngine.Random.Range(-1f, 1f),
                0.15f,
                UnityEngine.Random.Range(-1f, 1f)
            );
            Kick(randomDir, debugKickForce);
        }

        private void ValidateSoftPossessionBounds()
        {
            if (CurrentOwner == null)
            {
                ReleasePossession();
                return;
            }

            Vector3 delta = _rb.position - CurrentOwner.position;
            float flatDist = new Vector2(delta.x, delta.z).magnitude;

            if (flatDist > maxSoftPossessionDistance || _rb.position.y > maxSoftPossessionHeight)
            {
                ReleasePossession();
            }
        }

        private void UpdateGuidedDribble()
        {
            if (_dribblePoint == null || CurrentOwner == null)
            {
                ReleasePossession();
                return;
            }

            Vector3 targetPos = new Vector3(_dribblePoint.position.x, _worldRadius, _dribblePoint.position.z);

            Vector3 ownerOrigin = new Vector3(CurrentOwner.position.x, _worldRadius, CurrentOwner.position.z);
            Vector3 castVector = targetPos - ownerOrigin;
            float castDistance = castVector.magnitude;

            if (castDistance > 0.001f &&
                Physics.SphereCast(ownerOrigin, _worldRadius, castVector.normalized, out RaycastHit wallHit, castDistance, wallLayer))
            {
                float safeDist = Mathf.Max(0f, wallHit.distance - wallSafetyMargin);
                targetPos = ownerOrigin + castVector.normalized * safeDist;
            }

            Vector3 toTarget = targetPos - _rb.position;

            Vector2 flatDelta = new Vector2(toTarget.x, toTarget.z);
            if (flatDelta.magnitude > maxDribbleBreakDistance)
            {
                ReleasePossession();
                return;
            }

            Vector3 desiredVelocity = toTarget * dribbleFollowSpeed;
            if (desiredVelocity.magnitude > maxDribblePullSpeed)
            {
                desiredVelocity = desiredVelocity.normalized * maxDribblePullSpeed;
            }

            _rb.linearVelocity = desiredVelocity;
        }

        private void UpdateReleaseCollisionGrace()
        {
            if (HasOwner || _ignoredOwnerCollider == null) return;

            _ignoreCollisionTimer -= Time.fixedDeltaTime;
            if (_ignoreCollisionTimer <= 0f)
            {
                RestoreIgnoredOwnerCollision();
            }
        }

        private void UpdateTempIgnoredCollider()
        {
            if (_tempIgnoredCollider == null) return;

            _tempIgnoreTimer -= Time.fixedDeltaTime;
            if (_tempIgnoreTimer <= 0f)
            {
                RestoreTempIgnoredCollider();
            }
        }

        private void RestoreIgnoredOwnerCollision()
        {
            if (_ignoredOwnerCollider != null && _sphereCollider != null && _ignoredOwnerCollider != _tempIgnoredCollider)
            {
                Physics.IgnoreCollision(_sphereCollider, _ignoredOwnerCollider, false);
            }

            _ignoredOwnerCollider = null;
            _ignoreCollisionTimer = 0f;
        }

        private void RestoreTempIgnoredCollider()
        {
            if (_tempIgnoredCollider != null && _sphereCollider != null && _tempIgnoredCollider != _ignoredOwnerCollider)
            {
                Physics.IgnoreCollision(_sphereCollider, _tempIgnoredCollider, false);
            }

            _tempIgnoredCollider = null;
            _tempIgnoreTimer = 0f;
        }

        private void ResetToSafetyPosition()
        {
            ResetBall(safetyRespawnPosition);
        }

        private void CheckGrounded()
        {
            _isGrounded = Physics.Raycast(transform.position, Vector3.down, groundCheckDistance, groundLayer);
        }

        private void ApplyGroundFriction()
        {
            if (!_isGrounded) return;

            Vector3 vel = _rb.linearVelocity;
            Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);

            // Camada 1: arrasto proporcional suave (não mata chutes/passes longos)
            horizontalVel = Vector3.Lerp(horizontalVel, Vector3.zero, groundExtraDrag * Time.fixedDeltaTime);
            // Camada 2: atrito linear da grama sintética (faz toques curtos pararem com peso natural)
            horizontalVel = Vector3.MoveTowards(horizontalVel, Vector3.zero, turfRollingFriction * Time.fixedDeltaTime);

            _rb.linearVelocity = new Vector3(horizontalVel.x, vel.y, horizontalVel.z);
        }

        private void ClampMaxSpeed()
        {
            if (_rb.linearVelocity.magnitude > maxSpeed)
            {
                _rb.linearVelocity = _rb.linearVelocity.normalized * maxSpeed;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (_useGuidedControl) return;

            int layerBit = 1 << collision.gameObject.layer;

            if ((wallLayer.value & layerBit) != 0)
            {
                Vector3 vel = _rb.linearVelocity;
                vel.x *= wallBounceBoost;
                vel.z *= wallBounceBoost;
                vel.y = Mathf.Min(vel.y, maxBounceVerticalSpeed);

                _rb.linearVelocity = vel;
                ClampMaxSpeed();

                Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
                OnWallBounce?.Invoke(hitPoint);
                return;
            }

            if ((playerLayer.value & layerBit) != 0 && collision.transform != CurrentOwner)
            {
                Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
                Vector3 contactNormal = collision.contactCount > 0
                    ? collision.GetContact(0).normal
                    : (transform.position - collision.transform.position).normalized;

                Vector3 flatNormal = new Vector3(contactNormal.x, 0f, contactNormal.z);
                if (flatNormal.sqrMagnitude > 0.001f)
                {
                    flatNormal.Normalize();
                }

                Vector3 playerVel = Vector3.zero;
                if (collision.rigidbody != null)
                {
                    Vector3 rv = collision.rigidbody.linearVelocity;
                    playerVel = new Vector3(rv.x, 0f, rv.z);
                }

                Vector3 currentVel = _rb.linearVelocity;
                Vector3 deflected = new Vector3(currentVel.x, 0f, currentVel.z) * bodyDeflectionRestitution
                    + playerVel * bodyVelocityTransfer
                    + flatNormal * 1.4f;

                if (deflected.magnitude > maxBodyDeflectionSpeed)
                {
                    deflected = deflected.normalized * maxBodyDeflectionSpeed;
                }

                float liftY = Mathf.Clamp(currentVel.y * 0.5f, 0f, maxBodyDeflectionLift);
                _rb.linearVelocity = new Vector3(deflected.x, liftY, deflected.z);

                if (HasOwner && CurrentOwner != collision.transform)
                {
                    ReleasePossession();
                }

                OnPlayerBodyDeflection?.Invoke(collision.transform, hitPoint);
            }
        }
    }
}