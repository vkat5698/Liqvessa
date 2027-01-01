namespace Liqvessa.Core;

public static class GlassOptics
{
    public static byte[] CreateNormalMap(int width, int height, float radius)
    {
        if (width is < 16 or > 2048 || height is < 16 or > 2048 || !float.IsFinite(radius) || radius < 1)
            throw new ArgumentOutOfRangeException(nameof(width));
        radius = Math.Min(radius, Math.Min(width, height) / 2f);
        var pixels = new byte[checked(width * height * 4)];
        float halfWidth = width / 2f, halfHeight = height / 2f;
        float bevel = Math.Min(40, Math.Min(width, height) * 0.22f);
        for (int row = 0; row < height; ++row)
        {
            for (int column = 0; column < width; ++column)
            {
                float horizontal = column + 0.5f - halfWidth, vertical = row + 0.5f - halfHeight;
                float roundedX = Math.Abs(horizontal) - halfWidth + radius;
                float roundedY = Math.Abs(vertical) - halfHeight + radius;
                float outsideX = Math.Max(roundedX, 0), outsideY = Math.Max(roundedY, 0);
                float outsideLength = MathF.Sqrt(outsideX * outsideX + outsideY * outsideY);
                float distance = outsideLength + Math.Min(Math.Max(roundedX, roundedY), 0) - radius;
                float normalX = 0, normalY = 0;
                if (outsideLength > 0.001f)
                {
                    normalX = outsideX / outsideLength * Math.Sign(horizontal);
                    normalY = outsideY / outsideLength * Math.Sign(vertical);
                }
                else if (roundedX > roundedY) normalX = Math.Sign(horizontal);
                else normalY = Math.Sign(vertical);
                float rim = MathF.Pow(Math.Clamp(1 + distance / bevel, 0, 1), 1.5f);
                float bendX = normalX * rim * 0.43f - horizontal / halfWidth * 0.045f;
                float bendY = normalY * rim * 0.43f - vertical / halfHeight * 0.045f;
                int offset = (row * width + column) * 4;
                pixels[offset] = 128;
                pixels[offset + 1] = Channel(0.5f + bendY);
                pixels[offset + 2] = Channel(0.5f + bendX);
                pixels[offset + 3] = 255;
            }
        }
        return pixels;
    }

    private static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
}
