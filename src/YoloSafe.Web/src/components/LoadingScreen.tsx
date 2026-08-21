import type { Page } from '../App';
import { BrandMark } from './BrandMark';

export function LoadingScreen({ page }: { page: Page }) {
  if (page !== 'wallboard') {
    return <div className="management-loading" aria-busy="true" aria-label="正在加载管理中台">
      <aside><BrandMark/><div className="skeleton nav-skeleton"/><div className="skeleton nav-skeleton"/><div className="skeleton nav-skeleton"/></aside>
      <main>
        <div className="skeleton eyebrow-skeleton"/>
        <div className="skeleton title-skeleton"/>
        <div className="skeleton subtitle-skeleton"/>
        <div className="skeleton summary-skeleton"/>
        <div className="skeleton content-skeleton"/>
      </main>
    </div>;
  }

  return <main className="wallboard-loading" aria-busy="true" aria-label="正在建立安全态势连接">
    <header><BrandMark/><div><span>SECURITY OPERATIONS</span><strong>正在建立安全态势连接</strong></div><i className="loading-spinner"/></header>
    <section className="loading-metrics">{Array.from({ length: 6 }, (_, index) => <div className="skeleton" key={index}/>)}</section>
    <div className="loading-workspace">
      <section className="loading-cameras">{Array.from({ length: 9 }, (_, index) => <article className={`skeleton ${index === 0 ? 'hero' : ''}`} key={index}><i/><span/></article>)}</section>
      <aside><div className="skeleton rail-title"/>{Array.from({ length: 4 }, (_, index) => <div className="skeleton rail-item" key={index}/>)}</aside>
    </div>
  </main>;
}
