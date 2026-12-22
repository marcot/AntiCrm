import { type SVGProps, useId } from 'react'
import { cn } from '@/lib/utils'

/** Logo a colori (blu → viola → rosa, «a» bianca, puntino caldo): non dipende dal tema, i colori sono propri del marchio. */
export function Logo({ className, ...props }: SVGProps<SVGSVGElement>) {
  // Più logo nella stessa pagina (sidebar, accesso): gli id dei gradienti devono essere univoci.
  const id = useId().replace(/:/g, '')
  const fondo = `${id}-fondo`
  const luce = `${id}-luce`
  const punto = `${id}-punto`
  return (
    <svg
      viewBox='0 0 32 32'
      xmlns='http://www.w3.org/2000/svg'
      height='32'
      width='32'
      fill='none'
      className={cn('size-6', className)}
      {...props}
    >
      <title>AntiCRM</title>
      <defs>
        <linearGradient id={fondo} x1='3' y1='2' x2='29' y2='30' gradientUnits='userSpaceOnUse'>
          <stop offset='0' stopColor='#3B82F6' />
          <stop offset='0.5' stopColor='#7C3AED' />
          <stop offset='1' stopColor='#EC4899' />
        </linearGradient>
        <radialGradient
          id={luce}
          cx='0'
          cy='0'
          r='1'
          gradientUnits='userSpaceOnUse'
          gradientTransform='translate(8 5) rotate(45) scale(26)'
        >
          <stop offset='0' stopColor='#fff' stopOpacity='0.38' />
          <stop offset='1' stopColor='#fff' stopOpacity='0' />
        </radialGradient>
        <linearGradient id={punto} x1='23.5' y1='6.5' x2='27.5' y2='10.5' gradientUnits='userSpaceOnUse'>
          <stop offset='0' stopColor='#FDE047' />
          <stop offset='1' stopColor='#FB923C' />
        </linearGradient>
      </defs>
      <rect x='1' y='1' width='30' height='30' rx='9' fill={`url(#${fondo})`} />
      <rect x='1' y='1' width='30' height='30' rx='9' fill={`url(#${luce})`} />
      {/* «a» minuscola in IBM Plex Sans Bold, il carattere del sito, convertita in tracciato (nessun font da caricare). */}
      <path
        d='M21.12 23.89Q19.92 23.89 19.13 23.14Q18.33 22.39 18.12 21.12H17.94Q17.58 22.66 16.35 23.45Q15.11 24.25 13.31 24.25Q10.94 24.25 9.67 22.99Q8.41 21.73 8.41 19.65Q8.41 17.16 10.23 15.94Q12.05 14.72 15.17 14.72H17.67V13.73Q17.67 12.59 17.07 11.91Q16.47 11.24 15.05 11.24Q13.73 11.24 12.95 11.81Q12.17 12.38 11.66 13.1L9.01 10.76Q9.97 9.34 11.43 8.55Q12.89 7.75 15.38 7.75Q18.75 7.75 20.43 9.22Q22.12 10.7 22.12 13.52V20.43H23.59V23.89ZM14.96 21.15Q16.08 21.15 16.87 20.67Q17.67 20.19 17.67 19.11V17.25H15.5Q12.89 17.25 12.89 19.02V19.47Q12.89 20.34 13.43 20.75Q13.97 21.15 14.96 21.15Z'
        fill='#fff'
      />
      <circle cx='25.6' cy='8.4' r='2.3' fill={`url(#${punto})`} />
    </svg>
  )
}
