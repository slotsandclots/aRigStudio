# Does the game shader still match the editor?

`GameKits/Shared/aRigAnime.hlsl` is a copy of `AnimeShader.ShadePixel` in the language Unreal and
Unity use. The test `AnimeLookTests.TheGameShaderStillMatchesTheEditor` fails when the editor's
shading changes, so the copy is not forgotten, and `TheGameShaderIsTheOneThatWasChecked` fails when
the copy changes. After either, step 3 settles it. When the first one fails:

1. Make the same change in `GameKits/Shared/aRigAnime.hlsl`.
2. Write new samples from the editor (use the full path of this repository):

   ```sh
   ARIG_WRITE_LOOK_SAMPLES=/path/to/aRigStudio/Engine.Tests/Fixtures/anime-look-samples.json \
     dotnet test Engine.Tests -c Release --filter TheGameShaderStillMatchesTheEditor
   ```

3. Run the shader on the same samples. It has to say 0 are apart, and then notes which version of the
   shader it checked:

   ```sh
   node scripts/look-parity/check.mjs
   ```

   This needs Node with `playwright` and its Chromium, and the `glslang-tools` and `spirv-cross`
   packages. It translates the shader for the browser and runs it there, so no game engine is needed.
