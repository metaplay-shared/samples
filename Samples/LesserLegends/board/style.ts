// The look shared by the board, the hero showcase and the sea chart: where the sun shines from, and the ink color of outlines.
import * as THREE from 'three';

export const SUN = new THREE.Vector3(-0.3, 0.8, 0.62).normalize();
export const SUN_GLSL = `vec3(${SUN.toArray()
  .map((v) => v.toFixed(4))
  .join(',')})`;
// Ink, in linear color as the shaders write it.
export const INK_RGB = '.0075,.0065,.028';
