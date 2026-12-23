// aRigStudio anime look: the editor's own shading, for game engines.
//
// This is AnimeShader.ShadePixel (Studio/Engine/AnimeShader.cs) line for line, so a character is
// coloured the same in a game as in the editor. If you change one, change the other: the test
// AnimeLookTests fails when either changes and they were not compared again
// (scripts/look-parity/README.md says how to check and update it).
//
// Everything here works on display (sRGB) colours, as the editor does, and in view space:
// x right, y up, z towards the viewer. Each engine's own file converts to and from that.
// The file has no globals, no textures and no engine names, so Unreal can paste it into a
// Custom node and Unity can include it.

struct ARigStyle
{
    float roughness, specular, metallic, rim;
    float3 rimColor; float shadowShift;
    float3 shadowTint; float hasShadowTint;
    float hairRing, emissive, clearcoat, clearcoatRoughness;
    float3 hairRingColor; float sheen;
    float3 hairRingSecondary; float hasSecondaryRing;
    float3 sheenColor; float iridescence;
    float3 sssColor; float sss;
    float anisotropy, isSkin, isHair, receiveShadow;
    float overHairAlpha, outline, net;
};

struct ARigLight
{
    float3 keyDir, keyColor, rimDir, rimColor;
    float rimStrength;
    float3 ambient; float shadowDepth;
    float3 skyColor, bounceColor;
    // How strong the scene's extra effects are, as set in the editor.
    float hairSheen, sss, bounce, environment;
    // 0 is the two-tone anime look, 1 is the soft painted look.
    float soft;
    // 1 where the light reaches, 0 where another object's shadow falls. The editor has no such
    // shadow, so 1 gives exactly its picture.
    float lit;
};

// Reads one row of the character's look table: ten RGBA values, each 0 to 1.
// AnimeLook.Encode in the editor writes them.
ARigStyle ARigDecode(float4 t0, float4 t1, float4 t2, float4 t3, float4 t4, float4 t5, float4 t6, float4 t7, float4 t8, float4 t9)
{
    ARigStyle s;
    s.roughness = t0.x; s.specular = t0.y * 2.0; s.metallic = t0.z; s.rim = t0.w * 1.5;
    s.rimColor = t1.xyz; s.shadowShift = (t1.w * 255.0 - 128.0) / 250.0;
    s.shadowTint = t2.xyz; s.hasShadowTint = t2.w;
    s.hairRing = t3.x * 1.5; s.emissive = t3.y * 3.0; s.clearcoat = t3.z; s.clearcoatRoughness = t3.w;
    s.hairRingColor = t4.xyz; s.sheen = t4.w;
    s.hairRingSecondary = t5.xyz; s.hasSecondaryRing = t5.w;
    s.sheenColor = t6.xyz; s.iridescence = t6.w;
    s.sssColor = t7.xyz; s.sss = t7.w;
    s.anisotropy = t8.x; s.isSkin = t8.y; s.isHair = t8.z; s.receiveShadow = t8.w;
    s.overHairAlpha = t9.x; s.outline = t9.y; s.net = t9.z;
    return s;
}

float3 ARigToDisplay(float3 c)
{
    c = max(c, 0.0);
    return lerp(c * 12.92, 1.055 * pow(max(c, 0.0031308), 1.0 / 2.4) - 0.055, step(0.0031308, c));
}

float3 ARigToLinear(float3 c)
{
    c = max(c, 0.0);
    return lerp(c / 12.92, pow((max(c, 0.04045) + 0.055) / 1.055, 2.4), step(0.04045, c));
}

// Works for edges in either order, which HLSL's own smoothstep does not promise.
float ARigStep(float a, float b, float x)
{
    float t = saturate((x - a) / (b - a));
    return t * t * (3.0 - 2.0 * t);
}

float ARigPow(float x, float p) { return pow(max(x, 1e-6), p); }
float ARigLum(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

float ARigShoulder(float v)
{
    return v <= 0.82 ? v : 0.82 + 0.148 * (1.0 - exp(-(v - 0.82) * 3.2));
}

float3 ARigEnvironment(float3 refl, float roughness, ARigLight light)
{
    float r = clamp(roughness, 0.03, 1.0);
    float blur = r * 0.45;
    float up = ARigStep(-0.22 - blur, 0.35 + blur, refl.y);
    float3 env = lerp(light.bounceColor * 0.48, light.skyColor * 0.62, up);
    float horW = 0.16 + r * 0.36;
    env += light.keyColor * (exp(-(refl.y * refl.y) / (horW * horW)) * (0.28 * (1.0 - r * 0.55)));
    float boxTop = ARigStep(0.38 - blur, 0.56 + blur, refl.y) * (1.0 - ARigStep(0.84 - blur, 0.96 + blur, refl.y));
    float boxSide = ARigStep(-0.78 - blur, -0.52 + blur, refl.x) * (1.0 - ARigStep(0.18 - blur, 0.42 + blur, refl.x));
    env += light.keyColor * (boxTop * boxSide * (1.15 * ARigPow(1.0 - r * 0.72, 1.4)));
    float fillSide = ARigStep(0.46 - blur, 0.66 + blur, refl.x) * (1.0 - ARigStep(0.88 - blur, 0.98 + blur, refl.x));
    float fillVert = ARigStep(-0.35 - blur, -0.10 + blur, refl.y) * (1.0 - ARigStep(0.55 - blur, 0.78 + blur, refl.y));
    env += light.rimColor * (fillSide * fillVert * (0.85 * ARigPow(1.0 - r * 0.75, 1.4)));
    return env;
}

float3 ARigPearl(float ndotv, float ny)
{
    float phase = (1.0 - ndotv) * 5.2 + ny * 1.35;
    return 0.52 + 0.48 * cos(phase + float3(0.0, 2.094395, 4.188790));
}

float3 ARigShadowTint(float3 albedo, ARigStyle mat)
{
    float lum = ARigLum(albedo);
    if (mat.hasShadowTint < 0.5)
    {
        bool warmSkin = mat.isSkin > 0.5 || (albedo.x > albedo.y && albedo.y >= albedo.z * 0.82 && albedo.x > 0.32 && (albedo.x - albedo.z) < 0.52);
        if (!warmSkin) return float3(0.68, 0.67, 0.81);
        return lerp(float3(0.86, 0.63, 0.66), float3(0.74, 0.50, 0.41), 1.0 - ARigStep(0.42, 0.76, lum));
    }
    if (mat.isSkin > 0.5)
    {
        float tanFactor = 1.0 - ARigStep(0.44, 0.76, lum);
        if (tanFactor > 0.05 && mat.shadowTint.z >= mat.shadowTint.y * 0.95)
            return lerp(mat.shadowTint, float3(0.75, 0.51, 0.42), tanFactor * 0.82);
    }
    return mat.shadowTint;
}

float ARigZigzag(float x)
{
    float t = x * 0.318309886;
    float m = t - floor(t * 0.5) * 2.0;
    return (m < 0.75 ? m / 0.75 : (2.0 - m) / 1.25) * 2.0 - 1.0;
}

float3 ARigHairRing(float3 albedo, float3 n, float ndotv, float lit, ARigStyle mat, bool crisp)
{
    if (n.z < 0.10 || n.y < 0.08 || n.y > 0.70) return float3(0.0, 0.0, 0.0);
    float envelope = ARigStep(0.10, 0.34, n.z) * ARigStep(0.08, 0.20, n.y) * (1.0 - ARigStep(0.52, 0.70, n.y));
    float phase = atan2(n.x * 0.82, max(0.22, n.z)) * 6.5;
    float band = n.y + ARigZigzag(phase) * 0.042 + ARigZigzag(phase * 1.9 + 0.8) * 0.012;
    float weight = envelope * clamp(ndotv * 1.35, 0.25, 1.0) * (0.42 + 0.58 * lit);
    float d1 = abs(band - 0.36);
    float ring = crisp ? 1.0 - ARigStep(0.024, 0.064, d1) : (1.0 - ARigStep(0.020, 0.076, d1)) * 0.76;
    float lumScale = 1.0 - 0.58 * ARigStep(0.36, 0.85, ARigLum(albedo));
    float3 result = lerp(albedo * 1.24 + 0.22, mat.hairRingColor, 0.72) * (ring * mat.hairRing * weight * 0.56 * lumScale);
    if (mat.hasSecondaryRing > 0.5)
    {
        float fringe = (1.0 - ARigStep(0.012, 0.034, abs(band - 0.312))) * (1.0 - ring * 0.62);
        result += mat.hairRingSecondary * (fringe * mat.hairRing * weight * 0.36 * lumScale);
    }
    return result;
}

float ARigHairBand(float3 n, float3 view, float3 key, float2 uv, bool crisp)
{
    float3 h = key + view;
    float len = dot(h, h);
    if (len < 1e-8) return 0.0;
    h /= sqrt(len);
    float across = ARigStep(0.84, 1.0, dot(n, h));
    if (across <= 0.0) return 0.0;
    float2 f = frac(uv);
    float offset = 0.034 * sin(6.2831853 * (5.0 * f.x + f.y)) + 0.014 * sin(6.2831853 * (13.0 * f.x - f.y));
    float d = abs(n.y - h.y + offset);
    return across * (crisp ? 1.0 - ARigStep(0.018, 0.083, d) : 0.78 * (1.0 - ARigStep(0.0, 0.14, d)));
}

// The brushed-metal highlight, stretched across the surface.
float ARigBrushed(float3 n, float3 h, float ndoth, float roughness, bool soft)
{
    float3 t = normalize(cross(n, abs(n.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0)));
    float3 b = cross(n, t);
    float th = dot(t, h), bh = dot(b, h);
    float aT = soft ? 0.38 : 0.36;
    float aB = soft ? max(0.06, roughness * 0.35) : max(0.055, roughness * 0.32);
    float denom = max(0.08, ndoth);
    return exp(max(-20.0, -((th * th) / (aT * aT) + (bh * bh) / (aB * aB)) / (denom * denom)));
}

// albedo is a display colour; n, view and the light's directions are unit length, in view space.
// glow receives the part that should bloom. The result is a display colour.
float3 ARigShade(float3 albedo, float3 n, float3 view, float2 uv, ARigStyle mat, ARigLight light, out float3 glow)
{
    float roughness = clamp(mat.roughness, 0.05, 1.0);
    float specPow = exp2((1.0 - roughness) * 8.5 + 1.5);
    float coatRoughness = clamp(mat.clearcoatRoughness, 0.03, 0.6);
    float coatPow = exp2((1.0 - coatRoughness) * 9.0 + 2.0);
    bool skin = mat.isSkin > 0.5, hair = mat.isHair > 0.5, softLook = light.soft > 0.5;
    float ndotl = dot(n, light.keyDir);
    float ndotv = saturate(dot(n, view));
    float away = 1.0 - ndotv;
    float litWeight = 1.0;
    float3 halfway = normalize(light.keyDir + view);
    float ndoth = max(0.0, dot(n, halfway));
    float3 color;
    float3 peak = float3(0.0, 0.0, 0.0);

    if (mat.receiveShadow < 0.5)
    {
        color = albedo * (0.94 + 0.05 * max(0.0, ndotl));
        if (mat.specular > 0.01) color += light.keyColor * (ARigPow(ndoth, specPow) * mat.specular * 0.42);
        if (mat.iridescence > 0.01)
            color = lerp(color, color * (0.65 + ARigPearl(ndotv, n.y) * 0.72), mat.iridescence * (0.28 + 0.45 * ARigPow(away, 1.5)));
    }
    else
    {
        float3 tint = ARigShadowTint(albedo, mat);
        float3 shadowColor;
        float litGrad;
        if (!softLook)
        {
            float under = skin ? ARigStep(-0.20, -0.70, n.y) * 0.24 : 0.0;
            float t = ndotl + (skin ? mat.shadowShift * 0.45 : mat.shadowShift) - under;
            litWeight = skin ? ARigStep(-0.02, 0.085, t) : ARigStep(-0.025, 0.045, t);
            litWeight *= light.lit;
            if (skin) tint *= float3(0.95, 0.90, 0.91);
            tint = clamp(tint * clamp(light.shadowDepth / 0.76, 0.60, 1.12), float3(0.22, 0.20, 0.26), float3(0.95, 0.93, 0.96));
            shadowColor = albedo * tint * light.ambient + float3(0.014, 0.013, 0.024) * (1.0 - litWeight);
            litGrad = 0.94 + 0.075 * saturate(ndotl);
        }
        else
        {
            float under = skin ? ARigStep(-0.20, -0.70, n.y) * 0.18 : 0.0;
            litWeight = ARigStep(0.24, 0.78, ndotl * 0.5 + 0.5 + mat.shadowShift * 0.32 - under) * light.lit;
            float3 skinFloor = lerp(float3(0.89, 0.72, 0.74), float3(0.76, 0.53, 0.45), 1.0 - ARigStep(0.42, 0.76, ARigLum(albedo)));
            tint = skin ? lerp(tint, skinFloor, 0.15) : lerp(tint, float3(0.86, 0.85, 0.94), 0.18);
            shadowColor = albedo * tint * light.ambient;
            litGrad = 0.92 + 0.08 * saturate(ndotl);
        }
        float3 litColor = albedo * light.keyColor * litGrad;
        if (skin)
        {
            float dome = ARigStep(0.16, 0.72, n.y) * ARigStep(0.12, 0.78, ndotl) * ARigStep(0.18, 0.72, ndotv);
            litColor += (albedo * 0.35 + light.keyColor * 0.65) * (dome * (softLook ? 0.050 : 0.055));
        }
        color = lerp(shadowColor, litColor, litWeight);

        if (light.bounce > 0.005)
        {
            float b = clamp(light.bounce, 0.0, 1.5);
            float width = softLook ? 0.16 : 0.14;
            color *= 1.0 - (softLook ? 0.12 : 0.18) * b * exp(-((ndotl + 0.08) * (ndotl + 0.08)) / (width * width));
            float back = ARigStep(0.05, -0.55, ndotl) * (softLook ? 0.60 : 0.65) + ARigStep(0.15, -0.75, n.y) * (softLook ? 0.50 : 0.55);
            color += albedo * light.skyColor * (saturate(n.y * 0.5 + 0.5) * (softLook ? 0.08 : 0.10) * b);
            color += albedo * light.bounceColor * (back * (softLook ? 0.20 : 0.24) * b);
        }

        bool brushed = mat.anisotropy > 0.01 && !hair;
        if (mat.specular > 0.005 || mat.metallic > 0.005 || brushed)
        {
            float raw = ARigPow(ndoth, softLook ? specPow * 0.78 : specPow);
            if (brushed) raw = lerp(raw, max(raw, ARigBrushed(n, halfway, ndoth, roughness, softLook)), mat.anisotropy * (softLook ? 0.80 : 0.85));
            float amount;
            float3 tone;
            if (skin && mat.specular > 0.14)
            {
                float3 fillHalf = normalize(normalize(float3(-0.16, 0.14, 0.98)) + view);
                float satin = ARigPow(max(0.0, dot(n, fillHalf)), 11.5) * (softLook ? 0.24 : 0.26);
                float broad = ARigPow(ndoth, max(7.5, specPow * 0.12));
                float lobe = softLook ? broad * 0.40 + raw * 0.64 + satin : broad * 0.44 + raw * 0.66 + satin;
                amount = lobe * mat.specular * (softLook ? 0.38 + 0.62 * litWeight : 0.36 + 0.64 * litWeight);
                tone = lerp(light.keyColor, softLook ? albedo * 1.16 + 0.26 : albedo * 1.18 + 0.28, 0.36);
            }
            else if (hair)
            {
                amount = ARigPow(ndoth, softLook ? min(specPow * 0.75, 40.0) : min(specPow, 48.0)) * mat.specular * (softLook ? 0.50 : 0.55) * (0.45 + 0.55 * litWeight);
                tone = lerp(light.keyColor, albedo * 1.25 + 0.20, 0.45);
            }
            else if (!softLook)
            {
                amount = (0.52 * ARigStep(0.26, 0.44, raw) + 0.48 * raw) * mat.specular * (0.40 + 0.60 * litWeight);
                tone = lerp(light.keyColor, albedo * 1.45 + 0.12, mat.metallic);
            }
            else
            {
                amount = raw * mat.specular * (0.42 + 0.58 * litWeight) * 0.82;
                tone = lerp(light.keyColor, albedo * 1.35 + 0.10, mat.metallic);
            }
            color += tone * amount;
            float threshold = softLook ? 0.84 : 0.82;
            if (raw > threshold && mat.specular > 0.55) peak = tone * ((raw - threshold) * mat.specular * (softLook ? 1.2 : 1.4));
            if (!softLook && mat.metallic > 0.05)
            {
                float ry = 2.0 * ndotv * n.y - view.y;
                float sky = ARigStep(0.28, 0.72, ry) * 0.48 + ARigStep(-0.6, -0.1, ry) * 0.14;
                color = lerp(color, albedo * (0.45 + sky + away * away * 0.28) * light.keyColor + tone * (amount * 1.15), mat.metallic * 0.65);
            }
        }

        if (mat.hairRing > 0.01) color += ARigHairRing(albedo, n, ndotv, litWeight, mat, !softLook);

        if (mat.rim > 0.005)
        {
            float lum = ARigLum(albedo), side = dot(n, light.rimDir), amount;
            if (!softLook)
                amount = ARigStep(0.20, 0.48, ARigPow(away, 2.9) * clamp(side * 0.62 + 0.56, 0.18, 1.0)) * 0.48 * (1.0 - 0.58 * ARigStep(0.65, 0.96, lum));
            else
                amount = ARigPow(away, 3.2) * clamp(side * 0.5 + 0.6, 0.25, 1.0) * 0.30 * (1.0 - 0.65 * ARigStep(0.62, 0.95, lum));
            color += mat.rimColor * light.rimColor * (amount * mat.rim * light.rimStrength);
        }
    }

    if (light.hairSheen > 0.0 && hair && !skin && ndotl > 0.0 && ndotv > 0.0)
        color += light.keyColor * lerp(float3(1.0, 1.0, 1.0), mat.hairRingColor, 0.35) *
            (light.hairSheen * ARigHairBand(n, view, light.keyDir, uv, !softLook) * ARigStep(0.0, 0.45, ndotl) * ARigStep(0.0, 0.35, ndotv) * 0.32);

    if (mat.receiveShadow > 0.5)
    {
        float3 refl = 2.0 * ndotv * n - view;
        if (light.sss > 0.005 && mat.sss > 0.005)
        {
            float edge = ARigStep(-0.35, 0.05, ndotl) * (1.0 - ARigStep(0.02, 0.36, ndotl));
            float scatter = clamp((edge * 0.14 + (1.0 - saturate(ndotl)) * away * away * 0.24) * mat.sss * clamp(light.sss, 0.0, 1.2), 0.0, 0.24);
            color += albedo * lerp(mat.sssColor, float3(0.96, 0.72, 0.66), 0.45) * scatter;
        }
        if (light.environment > 0.005)
        {
            float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, mat.metallic);
            float3 fresnel = f0 + (1.0 - f0) * ARigPow(away, 5.0);
            color += ARigEnvironment(refl, roughness, light) * lerp(float3(1.0, 1.0, 1.0), albedo * 1.15, mat.metallic) * fresnel *
                (light.environment * (0.20 + 0.55 * (1.0 - roughness * 0.82)));
        }
        if (mat.clearcoat > 0.01)
        {
            float shine = ARigPow(ndoth, coatPow);
            float3 white = lerp(float3(1.0, 1.0, 1.0), light.keyColor, 0.35);
            color += white * (shine * mat.clearcoat * 0.68 * (0.35 + 0.65 * litWeight)) +
                ARigEnvironment(refl, coatRoughness, light) * ((0.04 + 0.96 * ARigPow(away, 4.2)) * mat.clearcoat * (0.16 + light.environment * 0.32));
            if (shine > 0.86 && mat.clearcoat > 0.5) peak += white * ((shine - 0.86) * mat.clearcoat);
        }
        if (mat.sheen > 0.01)
            color += mat.sheenColor * (ARigPow(away, 2.5) * (0.35 + 0.65 * ARigStep(-0.35, 0.65, ndotl)) * mat.sheen * 0.28 * (1.0 - 0.55 * ARigStep(0.72, 0.96, ARigLum(albedo))));
        if (mat.iridescence > 0.01)
            color += ARigPearl(ndotv, n.y) * (mat.iridescence * (0.10 + 0.38 * ARigPow(away, 1.8)) * (0.35 + 0.40 * litWeight));
    }

    if (mat.emissive > 0.2)
    {
        float3 shine = albedo * mat.emissive;
        if (mat.iridescence > 0.01) shine = lerp(shine, shine * (0.65 + ARigPearl(ndotv, n.y) * 0.75), mat.iridescence * 0.55);
        color += shine * 0.85;
        glow = shine;
    }
    else
    {
        if (mat.emissive > 0.001) color += albedo * (mat.emissive * 0.55);
        color = float3(ARigShoulder(color.x), ARigShoulder(color.y), ARigShoulder(color.z));
        glow = peak;
    }
    return saturate(color);
}

// How opaque a see-through surface is. alpha comes from its picture; color is the finished
// display colour. The editor blends display colours, while engines blend light, which makes dark
// threads and lashes look thinner than they should: blendsLight evens that out.
float ARigOpacity(float alpha, float3 color, ARigStyle mat, bool blendsLight)
{
    alpha = saturate(alpha);
    if (mat.net > 0.5) alpha = ARigStep(0.10, 0.72, alpha);
    if (blendsLight) alpha = lerp(1.0 - ARigPow(1.0 - alpha, 2.2), alpha, ARigLum(color));
    return alpha;
}

// The ink an outline is drawn with, as a display colour: warm on skin, tinted by the surface
// elsewhere. ink is the outline colour chosen in the editor.
// Pale hair takes the soft line the editor puts between its strands, so gaps in it never look black.
float3 ARigInk(float3 albedo, float3 ink, ARigStyle mat)
{
    float lum = ARigLum(albedo);
    if (mat.isSkin > 0.5)
    {
        float3 fair = lerp(float3(0.2902, 0.1686, 0.1725), ink, 0.22), bronze = lerp(float3(0.1569, 0.0824, 0.0706), ink, 0.25);
        return lerp(lerp(fair, bronze, 1.0 - ARigStep(0.42, 0.74, lum)), albedo * 0.30, 0.14);
    }
    float3 dark = lerp(ink, albedo * 0.20, 0.10);
    if (mat.isHair < 0.5) return dark;
    return lerp(dark, lerp(float3(0.3686, 0.4471, 0.5490), albedo * 0.46, 0.42), ARigStep(0.56, 0.78, lum));
}
