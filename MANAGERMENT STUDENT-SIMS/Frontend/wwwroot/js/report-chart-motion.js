(() => {
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  if (reduced.matches) return;
  const running = new Set();
  function animate(element, frames, delay = 0, duration = 650) {
    if (!element?.animate || reduced.matches) return;
    const animation = element.animate(frames, {duration, delay, easing: 'cubic-bezier(.2,.7,.2,1)', fill: 'backwards'});
    running.add(animation);
    animation.finished.then(() => running.delete(animation), () => running.delete(animation));
  }
  function reveal(chart) {
    if (chart.matches('.quality-bars')) {
      chart.querySelectorAll('.quality-bar').forEach((bar, index) => {
        animate(bar.querySelector('span'), [{transform:'scaleY(0)',opacity:0.3},{transform:'scaleY(1)',opacity:1}], index * 65);
        animate(bar.querySelector('strong'), [{opacity:0},{opacity:1}], 150 + index * 65, 350);
      });
      animate(chart.querySelector('.quality-median-line'), [{opacity:0},{opacity:1}], 400, 300);
    } else if (chart.matches('.quality-donut-layout')) {
      animate(chart.querySelector('.quality-donut'), [{opacity:0,transform:'scale(.92)'},{opacity:1,transform:'scale(1)'}], 0, 600);
      chart.querySelectorAll('.quality-legend>div').forEach((row, index) => {
        animate(row, [{opacity:0,transform:'translateX(6px)'},{opacity:1,transform:'translateX(0)'}], 80 + index * 55, 400);
      });
    } else {
      chart.querySelectorAll('progress').forEach(progress => progress.classList.add('report-progress-reveal'));
    }
  }
  const charts = document.querySelectorAll('.quality-bars,.quality-donut-layout,.quality-fill-list');
  if ('IntersectionObserver' in window) {
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) if (entry.isIntersecting) { observer.unobserve(entry.target); reveal(entry.target); }
    }, {threshold:0.15});
    charts.forEach(chart => observer.observe(chart));
  } else charts.forEach(reveal);
  reduced.addEventListener('change', () => {
    if (reduced.matches) { running.forEach(animation => animation.cancel()); document.querySelectorAll('.report-progress-reveal').forEach(element => element.classList.remove('report-progress-reveal')); }
  });
})();
