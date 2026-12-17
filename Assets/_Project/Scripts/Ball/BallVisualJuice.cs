using UnityEngine;
using UnityEngine.Rendering;
using Unity.Scripting.LifecycleManagement;

namespace Showtime7.Ball
{
    /// <summary>
    /// Adiciona leitura visual de futebol à bola sem interferir na física do BallController:
    /// - Giro realista contínuo (inclusive durante a condução no DribblePoint)
    /// - Textura procedural de gomos de alta visibilidade (zero Photoshop)
    /// - Sombra de contato colada no gramado que escala/desvanece com a altura
    /// </summary>
    [NoAutoStaticsCleanup]
    public class BallVisualJuice : MonoBehaviour
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");

        [Header("Referência Visual")]
        [Tooltip("Filho visual da esfera da bola (sem Collider). Se vazio, tenta localizar 'BallVisual'.")]
        [SerializeField] private Transform visualTarget;

        [Header("Giro Realista")]
        [Tooltip("Raio físico da bola em metros (padrão de esfera scale ~0.45 é ~0.225).")]
        [SerializeField] private float ballRadius = 0.225f;

        [Tooltip("Multiplicador sutil de giro para deixar a rotação ainda mais legível na câmera.")]
        [SerializeField] private float spinMultiplier = 1.15f;

        [Tooltip("Altura máxima acima do raio para considerar a bola em contato/próxima do gramado.")]
        [SerializeField] private float groundCheckMargin = 0.18f;

        [Tooltip("Desaceleração do giro quando a bola está no ar (chapéu / chute alto).")]
        [SerializeField] private float airSpinDecay = 1.2f;

        [Header("Textura Procedural (Gomos de Rua)")]
        [SerializeField] private bool applyProceduralPattern = true;
        [SerializeField] private Color basePanelColor = new Color(0.95f, 0.96f, 0.98f, 1f);
        [SerializeField] private Color darkPanelColor = new Color(0.11f, 0.13f, 0.18f, 1f);
        [SerializeField] private Color accentRimColor = new Color(0.05f, 0.78f, 0.92f, 1f);

        [Header("Sombra de Contato no Chão")]
        [SerializeField] private bool enableGroundShadow = true;
        [SerializeField] private float shadowGroundY = 0.025f;
        [SerializeField] private float shadowBaseScale = 0.62f;
        [SerializeField] private float shadowMinScale = 0.30f;
        [Range(0f, 1f)]
        [SerializeField] private float shadowMaxAlpha = 0.58f;
        [SerializeField] private float shadowFadeHeight = 4.5f;

        private Vector3 _lastPosition;
        private Quaternion _visualWorldRotation = Quaternion.identity;
        private Vector3 _lastSpinAxis = Vector3.right;
        private float _lastSpinDegPerSec;

        private Transform _shadowTransform;
        private MeshRenderer _shadowRenderer;
        private Material _runtimeBallMat;
        private Material _runtimeShadowMat;
        private Texture2D _ballPatternTex;
        private Texture2D _shadowTex;

        private void Awake()
        {
            if (visualTarget == null)
            {
                Transform found = transform.Find("BallVisual");
                visualTarget = found != null ? found : transform;
            }

            // Infere automaticamente o raio real se houver SphereCollider no root.
            if (TryGetComponent<SphereCollider>(out SphereCollider sphereCol))
            {
                float maxScale = Mathf.Max(transform.lossyScale.x, Mathf.Max(transform.lossyScale.y, transform.lossyScale.z));
                ballRadius = Mathf.Max(0.1f, sphereCol.radius * maxScale);
            }

            if (applyProceduralPattern)
            {
                SetupProceduralBallTexture();
            }

            if (enableGroundShadow)
            {
                CreateGroundShadow();
            }

            _lastPosition = transform.position;
            _visualWorldRotation = visualTarget.rotation;
        }

        private void OnDestroy()
        {
            if (_runtimeBallMat != null) Destroy(_runtimeBallMat);
            if (_runtimeShadowMat != null) Destroy(_runtimeShadowMat);
            if (_ballPatternTex != null) Destroy(_ballPatternTex);
            if (_shadowTex != null) Destroy(_shadowTex);
        }

        private void LateUpdate()
        {
            UpdateVisualRoll();
            UpdateGroundShadow();
        }

        private void UpdateVisualRoll()
        {
            Vector3 currentPos = transform.position;
            Vector3 delta = currentPos - _lastPosition;
            _lastPosition = currentPos;

            // Ignora saltos grandes (ex.: reset pós-gol ou respawn de segurança).
            if (delta.sqrMagnitude > 6.25f || Time.deltaTime <= 0.0001f)
            {
                _lastSpinDegPerSec = 0f;
                visualTarget.rotation = _visualWorldRotation;
                return;
            }

            float heightAboveGround = Mathf.Max(0f, currentPos.y - ballRadius);
            bool nearGround = heightAboveGround <= groundCheckMargin;

            Vector3 flatDelta = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flatDelta.magnitude;

            if (nearGround && flatDist > 0.0002f)
            {
                // Eixo perpendicular ao deslocamento no plano XZ gera rolamento fisicamente fiel.
                Vector3 rollAxis = Vector3.Cross(Vector3.up, flatDelta.normalized);
                float angleDeg = (flatDist / Mathf.Max(0.08f, ballRadius)) * Mathf.Rad2Deg * spinMultiplier;

                _visualWorldRotation = Quaternion.AngleAxis(angleDeg, rollAxis) * _visualWorldRotation;
                _lastSpinAxis = rollAxis;
                _lastSpinDegPerSec = Mathf.Clamp(angleDeg / Time.deltaTime, 0f, 1440f);
            }
            else if (!nearGround && _lastSpinDegPerSec > 1f)
            {
                // Mantém o giro vivo enquanto a bola cruza o ar após chute ou chapéu.
                _lastSpinDegPerSec = Mathf.Lerp(_lastSpinDegPerSec, 0f, airSpinDecay * Time.deltaTime);
                float airAngle = _lastSpinDegPerSec * Time.deltaTime;
                _visualWorldRotation = Quaternion.AngleAxis(airAngle, _lastSpinAxis) * _visualWorldRotation;
            }

            // Aplica rotação em espaço global para anular dupla rotação caso o Rigidbody também gire.
            visualTarget.rotation = _visualWorldRotation;
        }

        private void UpdateGroundShadow()
        {
            if (_shadowTransform == null || _shadowRenderer == null)
            {
                return;
            }

            Vector3 pos = transform.position;
            float height = Mathf.Max(0f, pos.y - ballRadius);
            float heightT = Mathf.Clamp01(height / Mathf.Max(0.5f, shadowFadeHeight));

            _shadowTransform.position = new Vector3(pos.x, shadowGroundY, pos.z);
            _shadowTransform.rotation = Quaternion.Euler(90f, 0f, 0f);

            float scale = Mathf.Lerp(shadowBaseScale, shadowMinScale, heightT);
            _shadowTransform.localScale = new Vector3(scale, scale, 1f);

            Color c = _runtimeShadowMat.color;
            c.a = Mathf.Lerp(shadowMaxAlpha, 0.10f, heightT);
            _runtimeShadowMat.color = c;
        }

        private void SetupProceduralBallTexture()
        {
            if (!visualTarget.TryGetComponent<MeshRenderer>(out MeshRenderer rend))
            {
                return;
            }

            _ballPatternTex = BuildSoccerBallTexture(128, 64);

            // Clona apenas 1 material único para a bola da partida, preservando o shader URP Lit.
            _runtimeBallMat = new Material(rend.sharedMaterial);
            if (_runtimeBallMat.HasProperty(BaseMapId))
            {
                _runtimeBallMat.SetTexture(BaseMapId, _ballPatternTex);
            }
            if (_runtimeBallMat.HasProperty(MainTexId))
            {
                _runtimeBallMat.SetTexture(MainTexId, _ballPatternTex);
            }

            rend.sharedMaterial = _runtimeBallMat;
        }

        private Texture2D BuildSoccerBallTexture(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;

            // 12 vértices de um icosaedro regular: gera 12 gomos perfeitamente simétricos sem costura.
            float phi = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] centers =
            {
                new Vector3(0,  1,  phi).normalized, new Vector3(0, -1,  phi).normalized,
                new Vector3(0,  1, -phi).normalized, new Vector3(0, -1, -phi).normalized,
                new Vector3( 1,  phi, 0).normalized, new Vector3(-1,  phi, 0).normalized,
                new Vector3( 1, -phi, 0).normalized, new Vector3(-1, -phi, 0).normalized,
                new Vector3( phi, 0,  1).normalized, new Vector3(-phi, 0,  1).normalized,
                new Vector3( phi, 0, -1).normalized, new Vector3(-phi, 0, -1).normalized
            };

            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                float theta = (1f - v) * Mathf.PI;
                float sinTheta = Mathf.Sin(theta);
                float cosTheta = Mathf.Cos(theta);

                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float lon = u * Mathf.PI * 2f;

                    Vector3 dir = new Vector3(
                        sinTheta * Mathf.Cos(lon),
                        cosTheta,
                        sinTheta * Mathf.Sin(lon));

                    float maxDot = -1f;
                    for (int k = 0; k < centers.Length; k++)
                    {
                        float d = Vector3.Dot(dir, centers[k]);
                        if (d > maxDot) maxDot = d;
                    }

                    Color pixelColor;
                    if (maxDot > 0.922f)
                    {
                        pixelColor = darkPanelColor;
                    }
                    else if (maxDot > 0.902f)
                    {
                        pixelColor = accentRimColor;
                    }
                    else
                    {
                        pixelColor = basePanelColor;
                    }

                    pixels[y * width + x] = pixelColor;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private void CreateGroundShadow()
        {
            GameObject shadowObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            shadowObj.name = "GroundShadow";

            if (shadowObj.TryGetComponent<Collider>(out Collider col))
            {
                // Destrói o MeshCollider antes do SetParent para não conflitar com o Rigidbody dinâmico da bola
                DestroyImmediate(col);
            }

            shadowObj.transform.SetParent(transform, true);

            _shadowTransform = shadowObj.transform;
            _shadowRenderer = shadowObj.GetComponent<MeshRenderer>();
            _shadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _shadowRenderer.receiveShadows = false;

            _shadowTex = BuildSoftShadowTexture(64);
            Shader shadowShader = Shader.Find("Sprites/Default");
            _runtimeShadowMat = new Material(shadowShader)
            {
                mainTexture = _shadowTex,
                color = new Color(0f, 0f, 0f, shadowMaxAlpha)
            };

            _shadowRenderer.sharedMaterial = _runtimeShadowMat;
        }

        private static Texture2D BuildSoftShadowTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            Color[] pixels = new Color[size * size];
            float half = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - dist);
                    alpha = alpha * alpha; // Borda suave e núcleo firme.
                    pixels[y * size + x] = new Color(0f, 0f, 0f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }
    }
}