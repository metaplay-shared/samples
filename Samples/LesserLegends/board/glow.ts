// The board's glow: three.js's UnrealBloomPass without its last step. That pass blends its glow over the whole picture,
// which costs a pass over every pixel of the composer's full-size target. This one leaves the glow in its own
// half-size target (glow), and the board's finish adds it as it draws the picture to the canvas. Hiding the stock pass's
// blend material would not do: any render into the multisampled full-size target resolves it again.
import type {
  Color,
  IUniform,
  ShaderMaterial,
  Vector2,
  WebGLRenderer,
  WebGLRenderTarget,
} from 'three';
import type { FullScreenQuad } from 'three/addons/postprocessing/Pass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';

/** A shader material with the named uniforms. */
type WithUniforms<K extends string> = ShaderMaterial & { uniforms: Record<K, IUniform> };

export class GlowPass extends UnrealBloomPass {
  // What UnrealBloomPass has and @types/three leaves out or types loosely: its private members, the uniforms its
  // constructor gives its materials, and the blur directions.
  declare private _fsQuad: FullScreenQuad;
  declare private _oldClearColor: Color;
  declare private _oldClearAlpha: number;
  declare highPassUniforms: Record<'tDiffuse' | 'luminosityThreshold', IUniform>;
  declare separableBlurMaterials: WithUniforms<'colorTexture' | 'direction'>[];
  declare compositeMaterial: WithUniforms<'bloomStrength' | 'bloomRadius' | 'bloomTintColors'>;
  declare static readonly BlurDirectionX: Vector2;
  declare static readonly BlurDirectionY: Vector2;

  /** The glow, half the picture's size, in linear light: to be added to the picture before its tones are mapped. */
  get glow() {
    return this.renderTargetsHorizontal[0]!.texture;
  }

  // UnrealBloomPass.render up to the blend, for three.js 0.187: the bright parts, their blur at each size, and the sizes
  // put together into the glow.
  render(renderer: WebGLRenderer, writeBuffer: WebGLRenderTarget, readBuffer: WebGLRenderTarget) {
    renderer.getClearColor(this._oldClearColor);
    this._oldClearAlpha = renderer.getClearAlpha();
    const oldAutoClear = renderer.autoClear;
    renderer.autoClear = false;
    renderer.setClearColor(this.clearColor, 0);

    this.highPassUniforms.tDiffuse.value = readBuffer.texture;
    this.highPassUniforms.luminosityThreshold.value = this.threshold;
    this._fsQuad.material = this.materialHighPassFilter;
    renderer.setRenderTarget(this.renderTargetBright);
    renderer.clear();
    this._fsQuad.render(renderer);

    let input = this.renderTargetBright;
    for (let i = 0; i < this.nMips; i++) {
      const blur = this.separableBlurMaterials[i]!;
      const horizontal = this.renderTargetsHorizontal[i]!;
      this._fsQuad.material = blur;
      blur.uniforms.colorTexture.value = input.texture;
      blur.uniforms.direction.value = GlowPass.BlurDirectionX;
      renderer.setRenderTarget(horizontal);
      renderer.clear();
      this._fsQuad.render(renderer);
      blur.uniforms.colorTexture.value = horizontal.texture;
      blur.uniforms.direction.value = GlowPass.BlurDirectionY;
      const vertical = this.renderTargetsVertical[i]!;
      renderer.setRenderTarget(vertical);
      renderer.clear();
      this._fsQuad.render(renderer);
      input = vertical;
    }

    const composite = this.compositeMaterial.uniforms;
    composite.bloomStrength.value = this.strength;
    composite.bloomRadius.value = this.radius;
    composite.bloomTintColors.value = this.bloomTintColors;
    this._fsQuad.material = this.compositeMaterial;
    renderer.setRenderTarget(this.renderTargetsHorizontal[0]!);
    renderer.clear();
    this._fsQuad.render(renderer);

    renderer.setClearColor(this._oldClearColor, this._oldClearAlpha);
    renderer.autoClear = oldAutoClear;
  }
}
