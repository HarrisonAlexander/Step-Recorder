import React from 'react';
import { AbsoluteFill, OffthreadVideo, staticFile } from 'remotion';
// Made in HyperFrames: edit intro/, then `node render.mjs intro` renders it again and joins it on.
export const SceneIntro: React.FC = () => <AbsoluteFill><OffthreadVideo muted src={staticFile('clips/intro.mp4')} style={{ width: '100%', height: '100%' }} /></AbsoluteFill>;
