using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public sealed class BatFlightTrail : MaskableGraphic
{
    private const float BurstSpacing = 0.06f;
    private static readonly (float Size, float Across, float Behind, float Brightness)[] BurstStars =
    {
        (0.48f, 0.08f, 0.24f, 1f),
        (0.31f, -0.44f, 0.06f, 0.85f),
        (0.25f, 0.48f, 0.35f, 0.82f),
        (0.19f, -0.20f, 0.18f, 0.72f),
        (0.28f, 0.26f, 0.48f, 0.80f)
    };

    private Sprite[] starSprites = Array.Empty<Sprite>();
    private readonly List<Image> spriteStars = new();
    private Func<float, Vector3> samplePath;
    private float head;
    private float window;
    private float starSize;

    protected override void Awake()
    {
        base.Awake();
        useLegacyMeshGeneration = false;
        raycastTarget = false;
    }

    protected override void OnDisable()
    {
        Clear();
        base.OnDisable();
    }

    public void SetStarSprites(Sprite[] sprites)
    {
        Clear();
        starSprites = Array.FindAll(sprites ?? Array.Empty<Sprite>(), sprite => sprite != null);
    }

    public void Draw(Func<float, Vector3> path, float time, float length, float maxStarSize)
    {
        samplePath = path;
        head = time;
        window = length;
        starSize = maxStarSize;
        if (starSprites.Length == 0)
            SetVerticesDirty();
        else
            RenderStars(null);
    }

    public void Clear()
    {
        samplePath = null;
        HideSpriteStars(0);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (starSprites.Length == 0)
            RenderStars(mesh);
    }

    private void RenderStars(VertexHelper mesh)
    {
        if (samplePath == null || head <= 0f || head >= 1f || window <= 0f || starSize <= 0f)
        {
            if (mesh == null)
                HideSpriteStars(0);
            return;
        }

        int first = Mathf.Max(0, Mathf.CeilToInt((head - window) / BurstSpacing));
        int last = Mathf.FloorToInt(head / BurstSpacing);
        float arrivalFade = Mathf.Clamp01((1f - head) / 0.15f);
        int visibleSprites = 0;

        for (int burst = first; burst <= last; burst++)
        {
            float time = burst * BurstSpacing;
            float freshness = Mathf.Clamp01(1f - (head - time) / window);
            Vector3 point = samplePath(time);
            Vector2 tangent = samplePath(Mathf.Min(1f, time + 0.002f))
                - samplePath(Mathf.Max(0f, time - 0.002f));
            tangent = tangent.normalized;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            float spread = starSize * Mathf.Lerp(0.70f, 1.20f, 1f - freshness);
            float mirror = burst % 2 == 0 ? 1f : -1f;
            float sway = Mathf.Sin(burst * 1.7f) * 0.22f;
            float sizeVariation = 0.85f + (burst % 4) * 0.08f;

            for (int i = 0; i < BurstStars.Length; i++)
            {
                var star = BurstStars[i];
                Vector3 center = point + (Vector3)(
                    (normal * (star.Across * mirror + sway) - tangent * star.Behind) * spread);
                float sizeWeight = Mathf.InverseLerp(0.19f * 0.85f, 0.48f * 1.09f, star.Size * sizeVariation);
                float diameter = Mathf.Lerp(20f, 35f, sizeWeight);
                float angle = Mathf.PI * 0.5f + ((burst + i) % 7 - 3) * 0.11f;
                Color tint = color;
                tint.a *= Mathf.Sqrt(freshness) * arrivalFade * star.Brightness;

                if (mesh != null)
                {
                    AddSparkle(mesh, center, diameter * 0.5f, angle, tint);
                }
                else
                {
                    int spriteIndex = (burst * BurstStars.Length + i) % starSprites.Length;
                    Color spriteColor = new Color(1f, 1f, 1f, tint.a);
                    PlaceSpriteStar(visibleSprites++, starSprites[spriteIndex], center, diameter, angle, spriteColor);
                }
            }
        }

        if (mesh == null)
            HideSpriteStars(visibleSprites);
    }

    private void PlaceSpriteStar(
        int slot, Sprite sprite, Vector3 center, float diameter, float angle, Color tint)
    {
        if (slot == spriteStars.Count)
        {
            var image = new GameObject("Trail Star", typeof(RectTransform), typeof(Image))
                .GetComponent<Image>();
            image.gameObject.layer = gameObject.layer;
            image.rectTransform.SetParent(rectTransform, false);
            image.raycastTarget = false;
            image.preserveAspect = true;
            spriteStars.Add(image);
        }

        Image star = spriteStars[slot];
        star.sprite = sprite;
        star.color = tint;
        star.rectTransform.localPosition = center;
        star.rectTransform.sizeDelta = Vector2.one * diameter;
        star.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg - 90f);
        star.gameObject.SetActive(true);
    }

    private void HideSpriteStars(int firstHidden)
    {
        for (int i = firstHidden; i < spriteStars.Count; i++)
            spriteStars[i].gameObject.SetActive(false);
    }

    private static void AddSparkle(VertexHelper mesh, Vector3 center, float radius, float angle, Color tint)
    {
        const int haloSides = 12;
        int haloStart = mesh.currentVertCount;
        Color halo = tint;
        halo.a *= 0.56f;
        Color edge = tint;
        edge.a = 0f;

        mesh.AddVert(center, halo, Vector2.zero);
        for (int i = 0; i < haloSides; i++)
        {
            float direction = -2f * Mathf.PI * i / haloSides;
            Vector3 offset = new Vector3(Mathf.Cos(direction), Mathf.Sin(direction)) * (radius * 1.75f);
            mesh.AddVert(center + offset, edge, Vector2.zero);
        }

        for (int i = 0; i < haloSides; i++)
            mesh.AddTriangle(haloStart, haloStart + 1 + i, haloStart + 1 + (i + 1) % haloSides);

        const int outlinePoints = 8;
        int coreStart = mesh.currentVertCount;
        Color core = Color.Lerp(tint, Color.white, 0.85f);
        core.a = tint.a;
        mesh.AddVert(center, core, Vector2.zero);

        for (int i = 0; i < outlinePoints; i++)
        {
            bool outerTip = i % 2 == 0;
            float direction = angle - i * Mathf.PI / 4f;
            float distance = radius * (outerTip ? 1f : 0.18f);
            Color tip = core;
            tip.a *= outerTip ? 0.25f : 0.70f;
            Vector3 offset = new Vector3(Mathf.Cos(direction), Mathf.Sin(direction)) * distance;
            mesh.AddVert(center + offset, tip, Vector2.zero);
        }

        for (int i = 0; i < outlinePoints; i++)
            mesh.AddTriangle(coreStart, coreStart + 1 + i, coreStart + 1 + (i + 1) % outlinePoints);
    }
}
