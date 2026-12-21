using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public sealed class BatFlightTrail : MaskableGraphic
{
    private const int StarsPerFlight = 80;

    private struct StarSample
    {
        public float Time;
        public float Across;
        public float Behind;
        public float Diameter;
        public float Angle;
        public float Opacity;
        public float LifetimeScale;
        public bool HasPosition;
        public Vector3 Position;
        public Vector2 Offset;
    }

    private Sprite[] starSprites = Array.Empty<Sprite>();
    private readonly List<Image> spriteStars = new();
    private readonly StarSample[] stars = new StarSample[StarsPerFlight];
    private System.Random random;
    private int visibleSpriteCount;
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

    public void Configure(Sprite[] sprites, float trailWindow)
    {
        Clear();
        random ??= new System.Random(GetInstanceID());
        starSprites = Array.FindAll(sprites ?? Array.Empty<Sprite>(), sprite => sprite != null);
        window = Mathf.Clamp01(trailWindow);

        if (starSprites.Length == 0 || window <= 0f)
            return;

        int capacity = Mathf.Min(StarsPerFlight, Mathf.CeilToInt(window * StarsPerFlight) + 2);
        while (spriteStars.Count < capacity)
        {
            var starObject = new GameObject("Trail Star", typeof(RectTransform), typeof(Image));
            starObject.SetActive(false);
            starObject.layer = gameObject.layer;

            Image image = starObject.GetComponent<Image>();
            image.rectTransform.SetParent(rectTransform, false);
            image.raycastTarget = false;
            image.preserveAspect = true;
            spriteStars.Add(image);
        }
    }

    public void Draw(Func<float, Vector3> path, float time, float maxStarSize)
    {
        if (path != null && samplePath != path && window > 0f)
            PrepareStars();

        samplePath = path;
        head = time;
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

    private void PrepareStars()
    {
        for (int i = 0; i < stars.Length; i++)
        {
            float size = NextFloat(0f, 1f);
            stars[i] = new StarSample
            {
                Time = (i + NextFloat(0.04f, 0.96f)) / StarsPerFlight,
                Across = NextFloat(-0.85f, 0.85f),
                Behind = NextFloat(0.08f, 0.55f),
                Diameter = Mathf.Lerp(20f, 35f, size * size),
                Angle = Mathf.PI * 0.5f + NextFloat(-0.55f, 0.55f),
                Opacity = NextFloat(0.60f, 1f),
                LifetimeScale = NextFloat(0.78f, 1f)
            };
        }
    }

    private float NextFloat(float min, float max)
    {
        return Mathf.Lerp(min, max, (float)random.NextDouble());
    }

    private void RenderStars(VertexHelper mesh)
    {
        if (samplePath == null || head <= 0f || head >= 1f || window <= 0f || starSize <= 0f)
        {
            if (mesh == null)
                HideSpriteStars(0);
            return;
        }

        int first = Mathf.Max(0, Mathf.FloorToInt((head - window) * StarsPerFlight));
        int last = Mathf.Min(stars.Length - 1, Mathf.FloorToInt(head * StarsPerFlight));
        float arrivalFade = Mathf.Clamp01((1f - head) / 0.15f);
        int visible = 0;

        for (int i = first; i <= last; i++)
        {
            ref StarSample star = ref stars[i];
            float age = head - star.Time;
            float lifetime = window * star.LifetimeScale;
            if (age <= 0f || age >= lifetime)
                continue;

            if (!star.HasPosition)
            {
                star.Position = samplePath(star.Time);
                Vector2 tangent = samplePath(Mathf.Min(1f, star.Time + 0.002f))
                    - samplePath(Mathf.Max(0f, star.Time - 0.002f));
                tangent.Normalize();
                Vector2 normal = new Vector2(-tangent.y, tangent.x);
                star.Offset = normal * star.Across - tangent * star.Behind;
                star.HasPosition = true;
            }

            float lifeProgress = age / lifetime;
            float spread = starSize * Mathf.Lerp(0.70f, 1.25f, lifeProgress);
            Vector3 center = star.Position + (Vector3)(star.Offset * spread);
            Color tint = color;
            tint.a *= Mathf.Clamp01(age / 0.018f) * Mathf.Sqrt(1f - lifeProgress)
                * arrivalFade * star.Opacity;

            if (mesh != null)
            {
                AddSparkle(mesh, center, star.Diameter * 0.5f, star.Angle, tint);
            }
            else
            {
                Sprite sprite = starSprites[i % starSprites.Length];
                Color spriteTint = new Color(1f, 1f, 1f, tint.a);
                PlaceSpriteStar(visible++, sprite, center, star.Diameter, star.Angle, spriteTint);
            }
        }

        if (mesh == null)
            HideSpriteStars(visible);
    }

    private void PlaceSpriteStar(
        int slot, Sprite sprite, Vector3 center, float diameter, float angle, Color tint)
    {
        Image star = spriteStars[slot];
        star.sprite = sprite;
        star.color = tint;

        RectTransform rect = star.rectTransform;
        rect.localPosition = center;
        rect.sizeDelta = Vector2.one * diameter;
        rect.localRotation = Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg - 90f);

        if (!star.gameObject.activeSelf)
            star.gameObject.SetActive(true);
    }

    private void HideSpriteStars(int firstHidden)
    {
        for (int i = firstHidden; i < visibleSpriteCount; i++)
            spriteStars[i].gameObject.SetActive(false);

        visibleSpriteCount = firstHidden;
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
