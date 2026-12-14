// Final screen-space pass: vignette, film grain, gentle contrast, chromatic aberration on impacts.
import * as THREE from 'three';
import { ShaderPass } from 'three/examples/jsm/postprocessing/ShaderPass.js';

export function makeGradePass() {
  return new ShaderPass({
    uniforms: { tDiffuse: { value: null }, time: { value: 0 }, impact: { value: 0 }, vig: { value: 0.32 } },
    vertexShader: 'varying vec2 vUv; void main(){ vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }',
    fragmentShader: `
      uniform sampler2D tDiffuse; uniform float time; uniform float impact; uniform float vig; varying vec2 vUv;
      float rnd(vec2 p){ return fract(sin(dot(p, vec2(12.9898,78.233)) + time*7.0) * 43758.5453); }
      void main(){
        vec2 d = vUv - 0.5;
        float ca = 0.0012 + impact * 0.008;
        vec3 c;
        c.r = texture2D(tDiffuse, vUv + d * ca).r;
        c.g = texture2D(tDiffuse, vUv).g;
        c.b = texture2D(tDiffuse, vUv - d * ca).b;
        // contrast + slight warm highlights / cool shadows
        c = mix(c, c * c * (3.0 - 2.0 * c), 0.18);
        float l = dot(c, vec3(0.299,0.587,0.114));
        c += vec3(0.02, 0.008, -0.012) * smoothstep(0.4, 1.0, l) + vec3(-0.008, 0.0, 0.014) * (1.0 - smoothstep(0.0, 0.35, l));
        // vignette
        c *= 1.0 - vig * smoothstep(0.35, 0.85, length(d * vec2(1.0, 0.8)));
        // grain
        c += (rnd(vUv * 900.0) - 0.5) * 0.028;
        gl_FragColor = vec4(c, 1.0);
      }`,
  });
}
