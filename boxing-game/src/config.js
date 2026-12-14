// Game data: punches, traits, roster, constants.

export const GAME_TITLE = 'TITLE SHOT';
export const RING_HALF = 2.75;          // half-size of the area inside the ropes (m)
export const FIGHTER_MIN_DIST = 0.62;   // closest two fighters' centers can get
export const STEP = 1 / 120;            // fixed logic step

// hand: lead / rear. path: straight / hook / upper.
// wind / ext / rec: seconds of wind-up, extension, recovery.
// twist: torso rotation (+ = rear shoulder forward). lunge: root step-in (m).
export const PUNCHES = {
  jab:    { id: 'jab',    name: 'Джеб',                 hand: 'lead', path: 'straight', wind: 0.05, ext: 0.11, rec: 0.17, dmg: 4.5, cost: 2.6, stun: 0.55, twist: -0.25, lunge: 0.07 },
  cross:  { id: 'cross',  name: 'Кросс',                hand: 'rear', path: 'straight', wind: 0.08, ext: 0.13, rec: 0.22, dmg: 9.0, cost: 5.0, stun: 1.0,  twist: 1.3,   lunge: 0.1 },
  lhook:  { id: 'lhook',  name: 'Боковой передней',     hand: 'lead', path: 'hook',     wind: 0.09, ext: 0.14, rec: 0.25, dmg: 10,  cost: 6.0, stun: 1.2,  twist: -1.05, lunge: 0.02 },
  rhook:  { id: 'rhook',  name: 'Боковой задней',       hand: 'rear', path: 'hook',     wind: 0.11, ext: 0.15, rec: 0.28, dmg: 12,  cost: 7.0, stun: 1.25, twist: 1.2,   lunge: 0.02 },
  lupper: { id: 'lupper', name: 'Апперкот передней',    hand: 'lead', path: 'upper',    wind: 0.09, ext: 0.14, rec: 0.26, dmg: 10,  cost: 6.0, stun: 1.35, twist: -0.6,  lunge: 0.02 },
  rupper: { id: 'rupper', name: 'Апперкот задней',      hand: 'rear', path: 'upper',    wind: 0.12, ext: 0.15, rec: 0.29, dmg: 13,  cost: 7.5, stun: 1.4,  twist: 0.85,  lunge: 0.02 },
};

export const TRAITS = {
  heavyHands:    { name: 'Тяжёлые руки',         desc: '+15% урона, удары сильнее потрясают соперника' },
  ironChin:      { name: 'Железная челюсть',     desc: 'Порог нокдауна выше на 25%' },
  counterMaster: { name: 'Мастер контратаки',    desc: 'Контрудары наносят на 40% больше урона' },
  bodySnatcher:  { name: 'Охотник за корпусом',  desc: 'Удары по корпусу +30% урона и сильнее выбивают выносливость' },
  slick:         { name: 'Скользкий',            desc: 'Уклоны на 40% быстрее, удар после уклона +20%' },
  engine:        { name: 'Мотор',                desc: 'Выносливость восстанавливается на 30% быстрее' },
  volume:        { name: 'Объёмник',             desc: 'Джеб и кросс тратят на 35% меньше выносливости' },
  secondWind:    { name: 'Второе дыхание',       desc: 'Раз за бой при сильном потрясении восстанавливает силы' },
  heart:         { name: 'Сердце чемпиона',      desc: 'Легче встать после нокдауна, лучше восстановление между раундами' },
  showman:       { name: 'Шоумен',               desc: 'Дразнилка восстанавливает выносливость и заводит зал' },
  finisher:      { name: 'Добивающий',           desc: '+35% урона по потрясённому сопернику' },
  quickHands:    { name: 'Быстрые руки',         desc: 'Удары на 12% быстрее' },
  ringGeneral:   { name: 'Хозяин ринга',         desc: 'Передвижение +15%, судьи ценят контроль ринга' },
  rockSolid:     { name: 'Глухая защита',        desc: 'Блок держит больше урона и тратит меньше сил' },
};

export const STYLES = {
  outboxer: 'Аутбоксер',
  swarmer: 'Средневик-прессинг',
  slugger: 'Панчер',
  counter: 'Контрпанчер',
  boxerpuncher: 'Боксёр-панчер',
};

// Preferred fighting distance by style (center to center, m).
// multiplier on (reach + 0.3)
export const STYLE_RANGE = {
  outboxer: 1.06, swarmer: 0.84, slugger: 0.93, counter: 0.97, boxerpuncher: 0.95,
};

// look: height (m), bulk (body width scale), muscle (0..1), belly (0..1),
// skin, hair style/color, beard, eyes, brows, trunks colors, gloves, boots.
export const ROSTER = [
  {
    id: 'volkov', name: 'Дмитрий Волков', nick: 'Ледокол', country: 'RU', weight: 'Тяжёлый вес', style: 'slugger', stance: 'orthodox', age: 31, record: '27-2-0 (24 KO)',
    stats: { power: 94, speed: 58, stamina: 66, chin: 90, defense: 60, footwork: 55 },
    traits: ['heavyHands', 'ironChin', 'finisher'],
    look: { height: 1.95, bulk: 1.2, muscle: 0.7, belly: 0.15, skin: '#e9c4a6', hair: 'buzz', hairColor: '#8a6a4a', beard: 'stubble', beardColor: '#7a5a3c', eye: '#5b7a9a',
      trunks: '#f2f2f2', trim: '#c41e2a', gloves: '#c41e2a', boots: '#f2f2f2', socks: '#ffffff', mouth: '#2a6fd6' },
  },
  {
    id: 'baptiste', name: 'Андре Батист', nick: 'Шёлк', country: 'FR', weight: 'Полусредний вес', style: 'outboxer', stance: 'orthodox', age: 27, record: '22-0-0 (9 KO)',
    stats: { power: 62, speed: 93, stamina: 85, chin: 62, defense: 92, footwork: 95 },
    traits: ['slick', 'volume', 'ringGeneral'],
    look: { height: 1.83, bulk: 0.92, muscle: 0.85, belly: 0, skin: '#5a3a26', hair: 'fade', hairColor: '#111111', beard: 'goatee', beardColor: '#111111', eye: '#2a1a10',
      trunks: '#14213d', trim: '#e0b84a', gloves: '#14213d', boots: '#e0b84a', socks: '#14213d', mouth: '#e0b84a' },
  },
  {
    id: 'sato', name: 'Кэндзи Сато', nick: 'Ронин', country: 'JP', weight: 'Лёгкий вес', style: 'counter', stance: 'southpaw', age: 29, record: '19-1-1 (12 KO)',
    stats: { power: 70, speed: 88, stamina: 78, chin: 70, defense: 90, footwork: 80 },
    traits: ['counterMaster', 'quickHands', 'slick'],
    look: { height: 1.74, bulk: 0.86, muscle: 0.8, belly: 0, skin: '#e8c39a', hair: 'short', hairColor: '#0d0d0d', beard: 'none', beardColor: '#0d0d0d', eye: '#20140c',
      trunks: '#0b0b0b', trim: '#d22630', gloves: '#f2f2f2', boots: '#0b0b0b', socks: '#0b0b0b', mouth: '#d22630' },
  },
  {
    id: 'alvarez', name: 'Матео Альварес', nick: 'Торито', country: 'MX', weight: 'Средний вес', style: 'swarmer', stance: 'orthodox', age: 25, record: '30-1-0 (25 KO)',
    stats: { power: 82, speed: 76, stamina: 92, chin: 84, defense: 68, footwork: 70 },
    traits: ['bodySnatcher', 'engine', 'heart'],
    look: { height: 1.76, bulk: 1.02, muscle: 0.85, belly: 0, skin: '#c48b5e', hair: 'curly', hairColor: '#2b1a10', beard: 'moustache', beardColor: '#2b1a10', eye: '#2a1a10',
      trunks: '#0f7a3c', trim: '#f2f2f2', gloves: '#0f7a3c', boots: '#f2f2f2', socks: '#0f7a3c', mouth: '#ffffff' },
  },
  {
    id: 'okafor', name: 'Айзек Окафор', nick: 'Большой Айк', country: 'NG', weight: 'Тяжёлый вес', style: 'slugger', stance: 'orthodox', age: 33, record: '24-3-0 (22 KO)',
    stats: { power: 98, speed: 55, stamina: 55, chin: 82, defense: 58, footwork: 50 },
    traits: ['heavyHands', 'finisher', 'secondWind'],
    look: { height: 1.97, bulk: 1.28, muscle: 0.75, belly: 0.3, skin: '#3d2618', hair: 'bald', hairColor: '#111111', beard: 'full', beardColor: '#111111', eye: '#1a0f08',
      trunks: '#6b1fa8', trim: '#e0b84a', gloves: '#e0b84a', boots: '#6b1fa8', socks: '#ffffff', mouth: '#6b1fa8' },
  },
  {
    id: 'obrien', name: 'Лиам О\'Брайен', nick: 'Ганнер', country: 'IE', weight: 'Полутяжёлый вес', style: 'boxerpuncher', stance: 'southpaw', age: 30, record: '26-2-1 (17 KO)',
    stats: { power: 80, speed: 78, stamina: 82, chin: 78, defense: 76, footwork: 78 },
    traits: ['heart', 'secondWind', 'rockSolid'],
    look: { height: 1.86, bulk: 1.06, muscle: 0.75, belly: 0, skin: '#f0cdb4', hair: 'short', hairColor: '#b4552a', beard: 'full', beardColor: '#a24a22', eye: '#4a7a4a',
      trunks: '#127a3a', trim: '#f29a1a', gloves: '#127a3a', boots: '#ffffff', socks: '#127a3a', mouth: '#f29a1a' },
  },
  {
    id: 'askarov', name: 'Тимур Аскаров', nick: 'Барс', country: 'KZ', weight: 'Средний вес', style: 'swarmer', stance: 'orthodox', age: 28, record: '21-0-0 (18 KO)',
    stats: { power: 86, speed: 80, stamina: 88, chin: 86, defense: 72, footwork: 74 },
    traits: ['engine', 'volume', 'ironChin'],
    look: { height: 1.79, bulk: 1.0, muscle: 0.9, belly: 0, skin: '#d9a97c', hair: 'buzz', hairColor: '#141414', beard: 'stubble', beardColor: '#141414', eye: '#1e140c',
      trunks: '#1b6fc4', trim: '#f5c400', gloves: '#1b6fc4', boots: '#f5c400', socks: '#1b6fc4', mouth: '#f5c400' },
  },
  {
    id: 'price', name: 'Джексон Прайс', nick: 'Голливуд', country: 'US', weight: 'Полусредний вес', style: 'outboxer', stance: 'orthodox', age: 26, record: '18-1-0 (11 KO)',
    stats: { power: 72, speed: 96, stamina: 74, chin: 58, defense: 82, footwork: 92 },
    traits: ['showman', 'quickHands', 'counterMaster'],
    look: { height: 1.84, bulk: 0.93, muscle: 0.9, belly: 0, skin: '#8a5a3a', hair: 'mohawk', hairColor: '#d8b040', beard: 'none', beardColor: '#111111', eye: '#2a1a10',
      trunks: '#e8e8e8', trim: '#d4af37', gloves: '#d4af37', boots: '#e8e8e8', socks: '#ffffff', mouth: '#d4af37' },
  },
];

export const REFEREE_LOOK = {
  height: 1.8, bulk: 0.98, muscle: 0.2, belly: 0.25, skin: '#d8b090', hair: 'short', hairColor: '#9a9a9a', beard: 'none', beardColor: '#888', eye: '#333',
  trunks: '#151515', trim: '#151515', gloves: '#d8b090', boots: '#111111', socks: '#111111', mouth: '#ffffff',
  outfit: 'referee', shirt: '#c9d6e8',
};

export const DIFFICULTY = {
  easy:   { name: 'Новичок',     react: 0.24, block: 0.3, slip: 0.1, aggr: 0.55, combo: 0.35, getup: 0.75 },
  normal: { name: 'Профи',       react: 0.15, block: 0.55, slip: 0.22, aggr: 0.75, combo: 0.6,  getup: 0.85 },
  hard:   { name: 'Чемпион',     react: 0.10, block: 0.6,  slip: 0.32, aggr: 0.9,  combo: 0.8,  getup: 0.92 },
  legend: { name: 'Легенда',     react: 0.07, block: 0.7,  slip: 0.45, aggr: 1.0,  combo: 0.95, getup: 0.97 },
};

export const DEFAULT_SETTINGS = {
  rounds: 6,
  roundLength: 120,
  difficulty: 'normal',
  hud: 'full',          // full / minimal
  volume: 0.8,
  rumble: true,
  quality: 'high',      // high / medium / low
};
