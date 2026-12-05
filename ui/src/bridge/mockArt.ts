// Генератор картинок-заглушек для мок-режима: самолёт в профиль в цветах ливреи.
// В реальном приложении здесь будут превью с flightsim.to.

export interface LiveryColors {
  body: string;    // верх фюзеляжа
  belly: string;   // низ
  tail: string;    // киль
  stripe: string;  // чит-линия
}

const SKIES = [
  ['#16233f', '#3b4f78', '#c98a52'], // сумерки
  ['#0b1426', '#1b2c4c', '#3a4f78'], // ночь
  ['#3c6ea8', '#86b2d8', '#d8e4ee'], // день
  ['#241a33', '#5b3b55', '#e0925a'], // закат
];

export function liveryArt(c: LiveryColors, skyIndex: number, ga = false): string {
  const sky = SKIES[skyIndex % SKIES.length];
  const lights = Array.from({ length: 14 }, (_, i) =>
    `<circle cx="${20 + i * 46}" cy="306" r="2.4" fill="#f5b24c" opacity="${0.55 + (i % 3) * 0.15}"/>`,
  ).join('');

  const plane = ga ? gaPlane(c) : airliner(c);

  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360">
<defs>
<linearGradient id="s" x1="0" y1="0" x2="0" y2="1">
<stop offset="0" stop-color="${sky[0]}"/><stop offset=".62" stop-color="${sky[1]}"/><stop offset="1" stop-color="${sky[2]}"/>
</linearGradient>
<linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#0d1626"/><stop offset="1" stop-color="#060b14"/></linearGradient>
<linearGradient id="sh" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".22"/><stop offset=".5" stop-color="#fff" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".25"/></linearGradient>
</defs>
<rect width="640" height="360" fill="url(#s)"/>
<rect y="268" width="640" height="92" fill="url(#g)"/>
<rect y="268" width="640" height="1.5" fill="#f5b24c" opacity=".35"/>
${lights}
<ellipse cx="330" cy="262" rx="250" ry="7" fill="#000" opacity=".35"/>
${plane}
</svg>`;
  return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
}

function airliner(c: LiveryColors): string {
  const fus = 'M96 168 C70 168 50 180 44 194 C50 208 70 216 100 216 L522 216 C552 216 584 202 604 186 L566 168 Z';
  return `
<clipPath id="f"><path d="${fus}"/></clipPath>
<path d="M300 208 L388 248 L420 248 L356 208 Z" fill="#1b2433"/>
<path d="${fus}" fill="${c.body}"/>
<g clip-path="url(#f)">
<rect x="0" y="198" width="640" height="30" fill="${c.belly}"/>
<rect x="0" y="194" width="640" height="5" fill="${c.stripe}"/>
<path d="${fus}" fill="url(#sh)"/>
</g>
<path d="M496 172 L556 88 L594 88 L590 182 Z" fill="${c.tail}"/>
<path d="M548 196 L612 206 L616 198 L566 188 Z" fill="${c.tail}"/>
<line x1="118" y1="184" x2="500" y2="184" stroke="#101a2a" stroke-width="5" stroke-dasharray="4 7" stroke-linecap="round" opacity=".75"/>
<path d="M62 186 L82 180 L86 188 L64 191 Z" fill="#101a2a"/>
<rect x="306" y="214" width="76" height="28" rx="14" fill="${c.belly}"/>
<rect x="306" y="214" width="76" height="28" rx="14" fill="url(#sh)"/>
<ellipse cx="380" cy="228" rx="6" ry="12" fill="#0e1522"/>`;
}

function gaPlane(c: LiveryColors): string {
  const fus = 'M150 196 C130 196 118 202 116 210 C120 220 136 224 160 224 L420 214 C450 212 480 206 500 200 L470 186 L210 184 Z';
  return `
<clipPath id="f"><path d="${fus}"/></clipPath>
<path d="M180 168 L470 164 L470 172 L180 178 Z" fill="${c.body}"/>
<path d="M180 168 L470 164 L470 172 L180 178 Z" fill="url(#sh)"/>
<line x1="250" y1="176" x2="270" y2="196" stroke="#1b2433" stroke-width="4"/>
<path d="${fus}" fill="${c.body}"/>
<g clip-path="url(#f)">
<rect x="0" y="210" width="640" height="20" fill="${c.belly}"/>
<rect x="0" y="206" width="640" height="4" fill="${c.stripe}"/>
<path d="${fus}" fill="url(#sh)"/>
</g>
<path d="M214 186 L250 184 L262 200 L218 202 Z" fill="#101a2a" opacity=".85"/>
<path d="M440 196 L476 136 L500 136 L498 200 Z" fill="${c.tail}"/>
<rect x="108" y="196" width="6" height="34" rx="3" fill="#2a3446"/>
<line x1="200" y1="224" x2="196" y2="246" stroke="#2a3446" stroke-width="3"/>
<circle cx="196" cy="250" r="7" fill="#141c29"/>`;
}
