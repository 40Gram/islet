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
  heart:         { name: 'Сердце чемпиона',      desc: 'Быстрее встаёт после падений, держит удар до последнего' },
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
    id: 'usach', model: 'borat', name: 'Борис Усманов', nick: 'Усач', country: 'KZ', weight: 'Средний вес', style: 'swarmer', stance: 'orthodox', age: 38, record: '19-7-2 (11 KO)',
    bio: 'Уличный боец старой школы. Не умеет сдаваться и любит работать на публику.',
    stats: { power: 74, speed: 72, stamina: 90, chin: 88, defense: 62, footwork: 70 },
    traits: ['heart', 'showman', 'engine'],
    signature: 'choke',
    look: { height: 1.84, bulk: 0.95 },
  },
  {
    id: 'rein', model: 'boxer', name: 'Маркус Рейн', nick: 'Палач', country: 'US', weight: 'Тяжёлый вес', style: 'slugger', stance: 'orthodox', age: 33, record: '31-4-0 (28 KO)',
    bio: 'Татуированный нокаутёр из подпольных боёв. Один точный удар — и свет гаснет.',
    stats: { power: 95, speed: 60, stamina: 70, chin: 86, defense: 64, footwork: 58 },
    traits: ['heavyHands', 'ironChin', 'finisher'],
    signature: 'execution',
    look: { height: 1.9, bulk: 1.15 },
  },
  {
    id: 'kai', model: 'thai', name: 'Кай Сомчай', nick: 'Кобра', country: 'TH', weight: 'Полусредний вес', style: 'counter', stance: 'orthodox', age: 27, record: '45-3-0 (30 KO)',
    bio: 'Чемпион тайского бокса. Ловит на встречных и уходит от ударов, будто их не было.',
    stats: { power: 78, speed: 94, stamina: 84, chin: 70, defense: 90, footwork: 92 },
    traits: ['counterMaster', 'quickHands', 'slick'],
    signature: 'cobra',
    look: { height: 1.76, bulk: 1.0 },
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
