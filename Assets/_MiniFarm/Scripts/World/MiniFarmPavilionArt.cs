using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Pavilion artwork. One imported texture, two cached sprite views.
    /// The two halves share the original building origin so only the roof fades.
    /// Slicing never reads/copies pixels or writes a Scene/serialized save field.
    /// </summary>
    public static class MiniFarmPavilionArt
    {
        public const string ResourcePath = "Pavilion/Pavilion";
        public const float WorldWidth = 5f;
        private static Sprite body;
        private static Sprite roof;

        public static bool TryGetSprites(out Sprite bodySprite, out Sprite roofSprite)
        {
            if (body == null || roof == null)
            {
                Texture2D texture = Resources.Load<Texture2D>(ResourcePath);
                if (texture == null || texture.width <= 0 || texture.width != texture.height)
                {
                    bodySprite = null;
                    roofSprite = null;
                    return false; // Existing serialized art remains a usable fallback.
                }

                ReleaseCachedSprites();
                // Use imported GPU dimensions, not source-file pixels or the
                // importer's PPU scaling. Max-size changes cannot resize the building.
                Rect full = new Rect(0f, 0f, texture.width, texture.height);
                float halfHeight = full.height * .5f;
                float pixelsPerUnit = full.width / WorldWidth;
                body = Sprite.Create(texture,
                    new Rect(full.x, full.y, full.width, halfHeight),
                    new Vector2(.5f, 1f), pixelsPerUnit, 0,
                    SpriteMeshType.FullRect, Vector4.zero, false);
                roof = Sprite.Create(texture,
                    new Rect(full.x, full.y + halfHeight, full.width, halfHeight),
                    new Vector2(.5f, 0f), pixelsPerUnit, 0,
                    SpriteMeshType.FullRect, Vector4.zero, false);
                body.name = "Pavilion_Runtime_Body";
                roof.name = "Pavilion_Runtime_Roof";
                body.hideFlags = HideFlags.DontSave;
                roof.hideFlags = HideFlags.DontSave;
            }
            bodySprite = body;
            roofSprite = roof;
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeCache()
        {
            ReleaseCachedSprites();
        }

        private static void ReleaseCachedSprites()
        {
            Release(body);
            Release(roof);
            body = null;
            roof = null;
        }

        private static void Release(Sprite sprite)
        {
            if (sprite == null) return;
            if (Application.isPlaying) Object.Destroy(sprite);
            else Object.DestroyImmediate(sprite);
        }
    }
}
