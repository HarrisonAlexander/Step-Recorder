import React from 'react';
import { AbsoluteFill, Html5Audio, Sequence, staticFile } from 'remotion';
import { SFX, VOICE, bgmVolume } from './audio';
import { SceneBrand, SceneGuide, SceneHook, ScenePublish, SceneRecord, SceneStudio, SceneWhy } from './scenesA';
import { SceneIntro } from './SceneIntro';
import { SceneAgent, SceneAsk, SceneOutro, SceneResult, SceneSkill, SceneTrain, SceneVideo } from './scenesB';
import { CAPTIONS, ORDER, SHOTS, ShotId } from './timeline';
import { C, Caption } from './ui';
export const SCENES: Record<ShotId, React.FC> = { intro: SceneIntro, hook: SceneHook, brand: SceneBrand, record: SceneRecord, why: SceneWhy, guide: SceneGuide, studio: SceneStudio, publish: ScenePublish, train: SceneTrain, video: SceneVideo, skill: SceneSkill, ask: SceneAsk, agent: SceneAgent, result: SceneResult, outro: SceneOutro };
export const Main: React.FC<{ bgm: boolean; visual?: boolean }> = ({ bgm, visual = true }) => (
  <AbsoluteFill style={{ background: C.bg }}>
    {visual && ORDER.map((id) => { const S = SCENES[id]; return <Sequence key={id} name={id} from={SHOTS[id].from} durationInFrames={SHOTS[id].dur}><S /></Sequence>; })}
    {visual && CAPTIONS.map((c, i) => <Sequence key={i} name={`caption ${i}`} from={c.from} durationInFrames={c.duration}><Caption words={c.words} duration={c.duration} /></Sequence>)}
    {VOICE.map((v) => <Sequence key={v.id} name={`voice ${v.id}`} from={v.from} durationInFrames={v.duration}><Html5Audio src={staticFile(v.src)} /></Sequence>)}
    {SFX.map((s, i) => <Sequence key={i} name={s.label} from={s.from} durationInFrames={s.duration}><Html5Audio src={staticFile(s.src)} volume={s.volume} /></Sequence>)}
    {bgm && <Html5Audio src={staticFile('audio/bgm-with-intro.wav')} volume={bgmVolume} />}
  </AbsoluteFill>
);
