using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace EdibleBingBong
{
    /// <summary>
    /// The ghost of an eaten Bing Bong. It exists only on the eater's machine:
    /// it floats beside them and repeats his voice lines.
    /// </summary>
    public sealed class BingBongGhost : MonoBehaviour
    {
        private sealed class Line
        {
            public AudioClip Clip;
            public string SubtitleId;
        }

        private static readonly Color GhostTint = new Color(0.75f, 1f, 0.95f, 0.5f);

        private readonly List<Line> lines = new List<Line>();
        private Character target;
        private AudioSource source;
        private TextMeshPro subtitles;
        private AnimationCurve subtitleScale;
        private Transform visuals;
        private Vector3 velocity;
        private float nextLine;
        private float squish;
        private Coroutine subtitleRoutine;

        /// <summary>Builds a ghost from a Bing Bong that is about to be consumed.</summary>
        public static void Spawn(Item item, Character eater)
        {
            var root = new GameObject("Bing Bong's Ghost");
            root.transform.SetPositionAndRotation(item.transform.position, item.transform.rotation);
            var ghost = root.AddComponent<BingBongGhost>();
            ghost.target = eater;
            ghost.BuildVisuals(item);
            ghost.BuildVoice(item.GetComponent<Action_AskBingBong>());
            ghost.nextLine = Time.time + Interval;
            Plugin.Log.LogInfo("Bing Bong's ghost has risen with " + ghost.lines.Count + " voice lines.");
        }

        private static float Interval => Mathf.Max(1f, Plugin.HauntInterval.Value);

        // A frozen copy of his meshes. Cloning the item itself would drag along its
        // PhotonView and Item scripts, so only the geometry is taken.
        private void BuildVisuals(Item item)
        {
            visuals = new GameObject("Visuals").transform;
            visuals.SetParent(transform, false);
            Shader ghostShader = Plugin.GhostTranslucent.Value ? Shader.Find("Sprites/Default") : null;

            foreach (Renderer renderer in item.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled || renderer.GetComponent<TMP_Text>() != null)
                {
                    continue;
                }
                Mesh mesh = null;
                Vector3 scale = Vector3.one;
                if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                {
                    // Baked without the renderer's scale, so the copy keeps scale one.
                    mesh = new Mesh();
                    skinned.BakeMesh(mesh);
                }
                else if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter))
                {
                    mesh = filter.sharedMesh;
                    scale = renderer.transform.lossyScale;
                }
                if (mesh == null)
                {
                    continue;
                }

                var part = new GameObject(renderer.name);
                part.transform.SetParent(visuals, false);
                part.transform.SetPositionAndRotation(renderer.transform.position, renderer.transform.rotation);
                part.transform.localScale = scale;
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var copy = part.AddComponent<MeshRenderer>();
                copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                copy.receiveShadows = false;

                Material[] originals = renderer.sharedMaterials;
                var materials = new Material[originals.Length];
                for (int i = 0; i < originals.Length; i++)
                {
                    materials[i] = ghostShader != null ? Ghostly(originals[i], ghostShader) : originals[i];
                }
                copy.sharedMaterials = materials;
            }
        }

        private static Material Ghostly(Material original, Shader shader)
        {
            var material = new Material(shader) { color = GhostTint, renderQueue = 3000 };
            Texture texture = FindTexture(original);
            if (texture != null)
            {
                material.mainTexture = texture;
            }
            return material;
        }

        private static Texture FindTexture(Material original)
        {
            if (original == null)
            {
                return null;
            }
            foreach (string name in new[] { "_MainTex", "_BaseMap", "_BaseTexture" })
            {
                if (original.HasProperty(name) && original.GetTexture(name) != null)
                {
                    return original.GetTexture(name);
                }
            }
            foreach (string name in original.GetTexturePropertyNames())
            {
                Texture texture = original.GetTexture(name);
                if (texture != null)
                {
                    return texture;
                }
            }
            return null;
        }

        private void BuildVoice(Action_AskBingBong ask)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.pitch = 0.9f;
            gameObject.AddComponent<AudioReverbFilter>().reverbPreset = AudioReverbPreset.Cave;
            if (ask == null)
            {
                return;
            }

            if (ask.source != null)
            {
                source.outputAudioMixerGroup = ask.source.outputAudioMixerGroup;
                source.volume = ask.source.volume;
                source.spatialBlend = ask.source.spatialBlend;
                source.rolloffMode = ask.source.rolloffMode;
                source.minDistance = ask.source.minDistance;
                source.maxDistance = ask.source.maxDistance;
            }
            if (ask.responses != null)
            {
                foreach (Action_AskBingBong.BingBongResponse response in ask.responses)
                {
                    if (response?.sfx != null && response.sfx.clips != null && response.sfx.clips.Length > 0)
                    {
                        lines.Add(new Line { Clip = response.sfx.clips[0], SubtitleId = response.subtitleID });
                    }
                }
            }
            subtitleScale = ask.scaleCurve;
            if (ask.subtitles != null)
            {
                Vector3 offset = ask.subtitles.transform.position - ask.transform.position;
                subtitles = Instantiate(ask.subtitles, transform);
                subtitles.transform.position = transform.position + offset;
                subtitles.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (target == null)
            {
                Destroy(gameObject);
                return;
            }
            Follow();

            // A short squish whenever he speaks, like being squeezed in the hand.
            squish = Mathf.MoveTowards(squish, 0f, Time.deltaTime * 3f);
            float s = Mathf.Sin(squish * Mathf.PI) * 0.25f;
            visuals.localScale = new Vector3(1f + s, 1f - s, 1f + s);

            if (Time.time >= nextLine)
            {
                nextLine = Time.time + Interval;
                Speak();
            }
        }

        // Hovers ahead of the eater, off to the right, and keeps looking at them.
        private void Follow()
        {
            Vector3 head = target.Head;
            Vector3 forward = Vector3.forward;
            Vector3 right = Vector3.right;
            if (MainCamera.instance != null)
            {
                Transform cam = MainCamera.instance.transform;
                forward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
                right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            }
            Vector3 bob = Vector3.up * (Mathf.Sin(Time.time * 1.7f) * 0.12f);
            Vector3 wanted = head + forward * 1.4f + right * 0.9f + Vector3.up * 0.25f + bob;
            transform.position = Vector3.SmoothDamp(transform.position, wanted, ref velocity, 0.6f);

            Vector3 toHead = head - transform.position;
            if (toHead.sqrMagnitude > 0.001f)
            {
                Quaternion look = Quaternion.LookRotation(toHead) * Quaternion.Euler(0f, Mathf.Sin(Time.time * 0.9f) * 15f, 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, Time.deltaTime * 4f);
            }
        }

        private void Speak()
        {
            if (lines.Count == 0)
            {
                return;
            }
            Line line = lines[Random.Range(0, lines.Count)];
            squish = 1f;
            source.Stop();
            source.PlayOneShot(line.Clip);
            if (subtitles != null && !string.IsNullOrEmpty(line.SubtitleId))
            {
                if (subtitleRoutine != null)
                {
                    StopCoroutine(subtitleRoutine);
                }
                subtitleRoutine = StartCoroutine(ShowSubtitle(line.SubtitleId));
            }
        }

        private IEnumerator ShowSubtitle(string subtitleId)
        {
            subtitles.text = LocalizedText.GetText(subtitleId);
            subtitles.gameObject.SetActive(true);
            float t = 0f;
            while (t < 1.8f / source.pitch)
            {
                t += Time.deltaTime;
                subtitles.alpha = Mathf.Clamp01(t * 12f);
                if (MainCamera.instance != null)
                {
                    Transform cam = MainCamera.instance.transform;
                    if (subtitleScale != null)
                    {
                        subtitles.transform.localScale = Vector3.one
                            * subtitleScale.Evaluate(Vector3.Distance(subtitles.transform.position, cam.position));
                    }
                    subtitles.transform.forward = cam.forward;
                }
                yield return null;
            }
            subtitles.gameObject.SetActive(false);
        }
    }
}
