/* ابزارهای تاریخ شمسی و انتخاب‌گر تاریخ — از نمونه‌ی ns-shemroon-pricing.html.
   تاریخ‌ها در API به شکل yyyy-MM-dd (میلادیِ تقویم تهران) رد و بدل می‌شوند و در UI شمسی نمایش داده می‌شوند. */
(function (w) {
  'use strict';
  function g2j(gy,gm,gd){var g=[0,31,59,90,120,151,181,212,243,273,304,334];var gy2=gm>2?gy+1:gy;var days=355666+365*gy+Math.floor((gy2+3)/4)-Math.floor((gy2+99)/100)+Math.floor((gy2+399)/400)+gd+g[gm-1];var jy=-1595+33*Math.floor(days/12053);days%=12053;jy+=4*Math.floor(days/1461);days%=1461;if(days>365){jy+=Math.floor((days-1)/365);days=(days-1)%365;}var jm=days<186?1+Math.floor(days/31):7+Math.floor((days-186)/30);var jd=1+(days<186?days%31:(days-186)%30);return[jy,jm,jd];}
  function j2g(jy,jm,jd){jy+=1595;var days=-355668+365*jy+Math.floor(jy/33)*8+Math.floor((jy%33+3)/4)+jd+(jm<7?(jm-1)*31:(jm-7)*30+186);var gy=400*Math.floor(days/146097);days%=146097;if(days>36524){gy+=100*Math.floor(--days/36524);days%=36524;if(days>=365)days++;}gy+=4*Math.floor(days/1461);days%=1461;if(days>365){gy+=Math.floor((days-1)/365);days=(days-1)%365;}var gd=days+1;var sa=[0,31,(gy%4===0&&gy%100!==0)||gy%400===0?29:28,31,30,31,30,31,31,30,31,30,31];var gm;for(gm=0;gm<13&&gd>sa[gm];gm++)gd-=sa[gm];return[gy,gm,gd];}
  var pad=function(n){return String(n).padStart(2,'0')};
  var faD=function(x){return String(x).replace(/\d/g,function(d){return'۰۱۲۳۴۵۶۷۸۹'[d]})};
  var toEn=function(s){return String(s||'').replace(/[۰-۹]/g,function(d){return'۰۱۲۳۴۵۶۷۸۹'.indexOf(d)}).replace(/[٠-٩]/g,function(d){return'٠١٢٣٤٥٦٧٨٩'.indexOf(d)})};
  var JM=['فروردین','اردیبهشت','خرداد','تیر','مرداد','شهریور','مهر','آبان','آذر','دی','بهمن','اسفند'];
  function isoToJ(iso){if(!iso)return'';var p=iso.slice(0,10).split('-').map(Number);var j=g2j(p[0],p[1],p[2]);return faD(j[0]+'/'+pad(j[1])+'/'+pad(j[2]))}
  function jToIso(s){var p=toEn(s).split(/[\/\-.]/).map(Number);if(p.length!==3||!p[0]||p[1]<1||p[1]>12||p[2]<1||p[2]>jMonthLen(p[0],p[1]))return null;var g=j2g(p[0],p[1],p[2]);return g[0]+'-'+pad(g[1])+'-'+pad(g[2])}
  function jParts(iso){var p=iso.slice(0,10).split('-').map(Number);return g2j(p[0],p[1],p[2])}
  function jIso(jy,jm,jd){var g=j2g(jy,jm,jd);return g[0]+'-'+pad(g[1])+'-'+pad(g[2])}
  function jLeap(y){var g=j2g(y,12,30);var b=g2j(g[0],g[1],g[2]);return b[1]===12&&b[2]===30}
  function jMonthLen(y,m){return m<=6?31:m<=11?30:(jLeap(y)?30:29)}
  var TZF=new Intl.DateTimeFormat('en-CA',{timeZone:'Asia/Tehran',year:'numeric',month:'2-digit',day:'2-digit'});
  function todayTehran(){return TZF.format(new Date())}
  function jRange(kind){var t=todayTehran();var p=jParts(t),y=p[0],m=p[1];
    if(kind==='today')return[t,t];
    if(kind==='month')return[jIso(y,m,1),jIso(y,m,jMonthLen(y,m))];
    if(kind==='prev'){var py=m===1?y-1:y,pm=m===1?12:m-1;return[jIso(py,pm,1),jIso(py,pm,jMonthLen(py,pm))]}
    if(kind==='year')return[jIso(y,1,1),jIso(y,12,jMonthLen(y,12))];}
  function jval(el){return jToIso(el.value)}
  function setJ(el,iso){el.value=isoToJ(iso)}

  /* ---------- انتخاب‌گر تاریخ شمسی ---------- */
  var JDP={el:null,input:null,y:0,m:0,
    open:function(input){this.close();this.input=input;var iso=jval(input)||todayTehran();var p=jParts(iso);this.y=p[0];this.m=p[1];
      var d=document.createElement('div');d.className='jdp'+(input.closest&&input.closest('.fca')?' fca-jdp':'');
      d.setAttribute('role','dialog');d.setAttribute('aria-label','انتخاب تاریخ');this.el=d;document.body.appendChild(d);this.render();this.place()},
    place:function(){var r=this.input.getBoundingClientRect();var wd=this.el.offsetWidth||268;
      var left=r.right+window.scrollX-wd;if(left<8)left=8;
      var top=r.bottom+window.scrollY+6;
      var h=this.el.offsetHeight||330;
      if(r.bottom+h+10>window.innerHeight&&r.top-h-6>0)top=r.top+window.scrollY-h-6;
      this.el.style.top=top+'px';this.el.style.left=left+'px'},
    render:function(){var y=this.y,m=this.m,len=jMonthLen(y,m);var first=new Date(jIso(y,m,1)+'T12:00:00').getDay();var off=(first+1)%7;
      var sel=jval(this.input),today=todayTehran();var cells='';for(var i=0;i<off;i++)cells+='<i class="blank"></i>';
      for(var d=1;d<=len;d++){var iso=jIso(y,m,d);var wdx=(off+d-1)%7;
        cells+='<button type="button" data-jd="'+iso+'" title="'+JM[m-1]+' '+faD(d)+'" class="'+(wdx===6?'fri ':'')+(iso===today?'today ':'')+(iso===sel?'sel':'')+'"'+(iso===sel?' aria-current="date"':'')+'>'+faD(d)+'</button>'}
      this.el.innerHTML='<div class="hd">'+
        '<span class="nav">'+
          '<button type="button" data-jnavy="-1" aria-label="سال قبل" title="سال قبل"><i class="ti ti-chevrons-right" aria-hidden="true"></i></button>'+
          '<button type="button" data-jnav="-1" aria-label="ماه قبل" title="ماه قبل"><i class="ti ti-chevron-right" aria-hidden="true"></i></button>'+
        '</span>'+
        '<b aria-live="polite">'+JM[m-1]+' <span>'+faD(y)+'</span></b>'+
        '<span class="nav">'+
          '<button type="button" data-jnav="1" aria-label="ماه بعد" title="ماه بعد"><i class="ti ti-chevron-left" aria-hidden="true"></i></button>'+
          '<button type="button" data-jnavy="1" aria-label="سال بعد" title="سال بعد"><i class="ti ti-chevrons-left" aria-hidden="true"></i></button>'+
        '</span></div>'+
        '<div class="g">'+['ش','ی','د','س','چ','پ','ج'].map(function(x){return'<span>'+x+'</span>'}).join('')+cells+'</div>'+
        '<div class="ft"><button type="button" class="btn ghost sm" data-jd="'+today+'">امروز</button><button type="button" class="btn ghost sm" data-jclose>بستن</button></div>'},
    navYear:function(k){this.y+=k;this.render()},
    nav:function(k){this.m+=k;if(this.m>12){this.m=1;this.y++}if(this.m<1){this.m=12;this.y--}this.render()},
    pick:function(iso){setJ(this.input,iso);this.input.style.borderColor='';this.input.dispatchEvent(new Event('change',{bubbles:true}));this.close()},
    close:function(){if(this.el){this.el.remove();this.el=null;this.input=null}}};
  document.addEventListener('mousedown',function(e){
    if(!JDP.el)return;var b=e.target.closest('.jdp [data-jd],.jdp [data-jnav],.jdp [data-jnavy],.jdp [data-jclose]');
    if(b){e.preventDefault();if(b.dataset.jnav)JDP.nav(+b.dataset.jnav);else if(b.dataset.jnavy)JDP.navYear(+b.dataset.jnavy);else if(b.dataset.jd)JDP.pick(b.dataset.jd);else JDP.close();return}
    if(!e.target.closest('.jdp')&&e.target!==JDP.input)JDP.close()});
  document.addEventListener('keydown',function(e){
    if(!JDP.el)return;
    if(e.key==='Escape'){var input=JDP.input;JDP.close();if(input)input.focus();e.preventDefault();return}
    if(e.key==='PageDown'||e.key==='PageUp'){e.preventDefault();JDP.nav(e.key==='PageDown'?1:-1)} });
  document.addEventListener('focusin',function(e){if(e.target.classList&&e.target.classList.contains('jdate'))JDP.open(e.target)});
  window.addEventListener('resize',function(){if(JDP.el)JDP.place()});

  w.J={g2j:g2j,j2g:j2g,pad:pad,faD:faD,toEn:toEn,JM:JM,isoToJ:isoToJ,jToIso:jToIso,jParts:jParts,jIso:jIso,jMonthLen:jMonthLen,
    todayTehran:todayTehran,jRange:jRange,jval:jval,setJ:setJ,
    jMonthLabel:function(iso){var p=jParts(iso);return JM[p[1]-1]+' '+faD(p[0])}};
})(window);
